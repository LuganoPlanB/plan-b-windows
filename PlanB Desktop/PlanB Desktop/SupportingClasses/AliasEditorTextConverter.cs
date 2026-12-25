// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
using System;
using System.Globalization;
using System.Windows.Data;
using PlanBDesktop.AppGrabber;
using PlanBDesktop.Common;
using PlanBDesktop.Common.Localization;

namespace PlanBDesktop.SupportingClasses
{
    public sealed class AliasEditorTextConverter : IValueConverter
    {
        public object Convert(object value, Type type, object parameter, CultureInfo culture) => value switch
        {
            AliasEditorMessage.Ready => DisplayString.sSettings_Aliases_Ready,
            AliasEditorMessage.Loading => DisplayString.sSettings_Aliases_Loading,
            AliasEditorMessage.Review => DisplayString.sSettings_Aliases_Review,
            AliasEditorMessage.Invalid => DisplayString.sSettings_Aliases_Invalid,
            AliasEditorMessage.Confirm => DisplayString.sSettings_Aliases_Confirm,
            AliasEditorMessage.SharedConfirm => DisplayString.sSettings_Aliases_SharedConfirm,
            AliasEditorMessage.Unsaved => DisplayString.sSettings_Aliases_Unsaved,
            AliasEditorMessage.Protected => DisplayString.sSettings_Aliases_Protected,
            AliasEditorMessage.Conflict => DisplayString.sSettings_Aliases_Conflict,
            AliasEditorMessage.Refused => DisplayString.sSettings_Aliases_Refused,
            AliasEditorMessage.ExportRequired => DisplayString.sSettings_Aliases_ExportRequired,
            AliasEditorMessage.Exported => DisplayString.sSettings_Aliases_Exported,
            AliasEditorMessage.Unchanged => DisplayString.sSettings_Aliases_Unchanged,
            AliasEditorMessage.Saved => DisplayString.sSettings_Aliases_Saved,
            AliasEditorMessage.SavedChanged => DisplayString.sSettings_Aliases_SavedChanged,
            AliasEditorMessage.Applied => DisplayString.sSettings_Aliases_Applied,
            AliasEditorMessage.ReloadRejected => DisplayString.sSettings_Aliases_ReloadRejected,
            AppNameSource.UserAumidAlias or AppNameSource.UserExecutableAlias => DisplayString.sSettings_Aliases_SourceUser,
            AppNameSource.ShippedAumidAlias or AppNameSource.ShippedExecutableAlias => DisplayString.sSettings_Aliases_SourceBuiltIn,
            AppNameSource.PackagedName => DisplayString.sSettings_Aliases_SourcePackage,
            AppNameSource.ProductName => DisplayString.sSettings_Aliases_SourceProduct,
            AppNameSource.FileDescription => DisplayString.sSettings_Aliases_SourceMetadata,
            AppNameSource.ExecutableStem => DisplayString.sSettings_Aliases_SourceExecutable,
            AppNameSource.Generic => DisplayString.sSettings_Aliases_SourceGeneric,
            ConfigurationDiagnostic diagnostic => $"{diagnostic.File}:{diagnostic.Line}:{diagnostic.Column}",
            _ => ""
        };
        public object ConvertBack(object value, Type type, object parameter, CultureInfo culture) => Binding.DoNothing;
    }
}
