// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace PlanBDesktop.Application.Structs
{
    public enum ActionScope { Shell, Application, Window }
    public enum ActionValueKind { Boolean, Integer, Choice }

    public sealed record ActionContext([property: JsonRequired] ActionScope Scope, string Target = null);
    public sealed record ActionArgument([property: JsonRequired] string Name, [property: JsonRequired] JsonElement Value);
    public sealed record ActionRequest([property: JsonRequired] string Id, [property: JsonRequired] ActionContext Context,
        [property: JsonRequired] IReadOnlyList<ActionArgument> Arguments);
    public sealed record ActionParameterSchema([property: JsonRequired] string Name, [property: JsonRequired] ActionValueKind Kind, bool Required = false,
        int Minimum = 0, int Maximum = 0, IReadOnlyList<string> Choices = null);
    public sealed record ActionDescriptor([property: JsonRequired] string Id, [property: JsonRequired] ActionScope Scope,
        [property: JsonRequired] bool RequiresConfirmation, [property: JsonRequired] IReadOnlyList<ActionParameterSchema> Parameters);

    // This is a bounded action DTO codec, not a desktop configuration format.
    // Validation creates a private typed parameter array without executing code.
    public static class ActionValidation
    {
        private static readonly JsonSerializerOptions Options = new JsonSerializerOptions
        {
            UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
            MaxDepth = 8,
            Converters = { new StrictEnum<ActionScope>(), new StrictEnum<ActionValueKind>() }
        };

        private sealed class StrictEnum<T> : JsonConverter<T> where T : struct, Enum
        {
            public override T Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
            {
                if (reader.TokenType != JsonTokenType.String) throw new JsonException();
                var name = reader.GetString();
                if (!Enum.GetNames<T>().Contains(name, StringComparer.Ordinal)) throw new JsonException();
                return Enum.Parse<T>(name);
            }
            public override void Write(Utf8JsonWriter writer, T value, JsonSerializerOptions options)
            {
                if (!Enum.IsDefined(value)) throw new JsonException();
                writer.WriteStringValue(value.ToString());
            }
        }

        public static bool Identifier(string text) => text != null && text.Length is > 0 and <= 128 &&
            text.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '_' or '-');

        public static ActionDescriptor Freeze(ActionDescriptor descriptor)
        {
            if (descriptor == null || !Identifier(descriptor.Id) || !Enum.IsDefined(descriptor.Scope) ||
                descriptor.Parameters == null || descriptor.Parameters.Count > 8)
                throw new ArgumentException("Invalid action descriptor.");
            var names = new HashSet<string>(StringComparer.Ordinal);
            var parameters = new List<ActionParameterSchema>();
            var supplied = descriptor.Parameters.Take(9).ToArray();
            if (supplied.Length > 8) throw new ArgumentException("Too many action parameters.");
            foreach (var item in supplied)
            {
                if (item == null || !Identifier(item.Name) || !names.Add(item.Name) || !Enum.IsDefined(item.Kind) ||
                    item.Minimum < -1000000 || item.Maximum > 1000000 || item.Minimum > item.Maximum ||
                    (item.Kind != ActionValueKind.Integer && (item.Minimum != 0 || item.Maximum != 0)))
                    throw new ArgumentException("Invalid action parameter schema.");
                var choices = item.Choices?.Take(33).ToArray() ?? Array.Empty<string>();
                if ((item.Kind == ActionValueKind.Choice && (choices.Length is 0 or > 32 ||
                    choices.Any(value => !Identifier(value) || value.Length > 64) ||
                    choices.Distinct(StringComparer.Ordinal).Count() != choices.Length)) ||
                    (item.Kind != ActionValueKind.Choice && choices.Length != 0))
                    throw new ArgumentException("Invalid action choices.");
                parameters.Add(item with { Choices = Array.AsReadOnly(choices) });
            }
            var result = descriptor with { Parameters = parameters.AsReadOnly() };
            if (System.Text.Encoding.UTF8.GetByteCount(Serialize(result)) > 4096)
                throw new ArgumentException("Action descriptor exceeds the codec bound.");
            return result;
        }

        public static bool TryParameters(ActionDescriptor descriptor, ActionRequest request,
            out (string name, object value)[] parameters)
        {
            try { return Parameters(descriptor, request, out parameters); }
            catch (Exception) { parameters = null; return false; }
        }

        private static bool Parameters(ActionDescriptor descriptor, ActionRequest request,
            out (string name, object value)[] parameters)
        {
            parameters = null;
            if (request == null || request.Id != descriptor.Id || request.Context == null ||
                request.Context.Scope != descriptor.Scope || request.Arguments == null || request.Arguments.Count > 8 ||
                !ValidContext(request.Context)) return false;
            var values = new List<(string, object)>();
            var names = new HashSet<string>(StringComparer.Ordinal);
            var supplied = request.Arguments.Take(9).ToArray();
            if (supplied.Length > 8) return false;
            foreach (var argument in supplied)
            {
                if (argument == null || !Identifier(argument.Name) || !names.Add(argument.Name)) return false;
                var schema = descriptor.Parameters.FirstOrDefault(item => item.Name == argument.Name);
                if (schema == null) return false;
                object value;
                switch (schema.Kind)
                {
                    case ActionValueKind.Boolean:
                        if (argument.Value.ValueKind is not (JsonValueKind.True or JsonValueKind.False)) return false;
                        value = argument.Value.GetBoolean();
                        break;
                    case ActionValueKind.Integer:
                        if (argument.Value.ValueKind != JsonValueKind.Number || !argument.Value.TryGetInt32(out int number) || number < schema.Minimum || number > schema.Maximum) return false;
                        value = number;
                        break;
                    case ActionValueKind.Choice:
                        if (argument.Value.ValueKind != JsonValueKind.String) return false;
                        var text = argument.Value.GetString();
                        if (!schema.Choices.Contains(text, StringComparer.Ordinal)) return false;
                        value = text;
                        break;
                    default: return false;
                }
                values.Add((argument.Name, value));
            }
            if (descriptor.Parameters.Any(item => item.Required && !names.Contains(item.Name))) return false;
            parameters = values.ToArray();
            return true;
        }

        public static bool ValidContext(ActionContext context) => context != null && (context.Scope switch
        {
            ActionScope.Shell => context.Target == null,
            ActionScope.Application => Token(context.Target, "catalog.", 64),
            ActionScope.Window => Token(context.Target, "window.", 32),
            _ => false
        });

        private static bool Token(string value, string prefix, int count) => value != null &&
            value.Length == prefix.Length + count && value.StartsWith(prefix, StringComparison.Ordinal) &&
            value.AsSpan(prefix.Length).IndexOfAnyExcept("0123456789abcdef") < 0;

        public static string Serialize(ActionRequest request) => JsonSerializer.Serialize(request, Options);
        public static string Serialize(ActionDescriptor descriptor) => JsonSerializer.Serialize(descriptor, Options);

        public static bool TryReadRequest(string json, out ActionRequest request) => Read(json, out request);
        public static bool TryReadDescriptor(string json, out ActionDescriptor descriptor)
        {
            descriptor = null;
            try
            {
                if (!Read<ActionDescriptor>(json, out var value)) return false;
                descriptor = Freeze(value);
                return true;
            }
            catch (Exception) { return false; }
        }

        private static bool Read<T>(string json, out T value) where T : class
        {
            value = null;
            if (json == null || json.Length > 4096 || System.Text.Encoding.UTF8.GetByteCount(json) > 4096) return false;
            try
            {
                using var document = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 8 });
                if (!Unique(document.RootElement)) return false;
                value = JsonSerializer.Deserialize<T>(json, Options);
                return value != null;
            }
            catch (Exception) { return false; }
        }

        private static bool Unique(JsonElement element)
        {
            if (element.ValueKind == JsonValueKind.Object)
            {
                var names = new HashSet<string>(StringComparer.Ordinal);
                foreach (var property in element.EnumerateObject())
                    if (!names.Add(property.Name) || !Unique(property.Value)) return false;
            }
            else if (element.ValueKind == JsonValueKind.Array)
                foreach (var item in element.EnumerateArray()) if (!Unique(item)) return false;
            return true;
        }
    }
}
