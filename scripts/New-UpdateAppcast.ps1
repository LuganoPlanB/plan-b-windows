# SPDX-License-Identifier: GPL-3.0-or-later
# Copyright (C) 2026-2027 Denis Roio, Plan B foundation

#requires -Version 7.0
param(
    [Parameter(Mandatory)][string]$Tag,
    [Parameter(Mandatory)][string]$ReleaseDirectory,
    [Parameter(Mandatory)][string]$OutputPath,
    [Parameter(Mandatory)][string]$PublicKey,
    [Parameter(Mandatory)][string]$PrivateKeyFile
)

$ErrorActionPreference = 'Stop'
if ($Tag -cnotmatch '^v(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)$') { throw 'Invalid release tag.' }
if ($PublicKey -cnotmatch '^[A-Za-z0-9+/]{43}=$' -or [Convert]::FromBase64String($PublicKey).Length -ne 32) {
    throw 'Expected a Base64 Ed25519 public key.'
}
Import-Module "$PSScriptRoot/ReleaseManifest.psm1"
$manifest = Assert-ReleaseArtifacts $ReleaseDirectory
Assert-PublicRelease $manifest
$version = $Tag.Substring(1)
$name = "plan-b-windows-$version-x64.exe"
if ($manifest.version -cne $version -or $manifest.installer.path -cne $name) {
    throw 'Release assets do not match the appcast version.'
}
if ($manifest.toolchain.updatePublicKey -cne $PublicKey) {
    throw 'The appcast public key does not match the packaged release.'
}
$installer = (Resolve-Path -LiteralPath (Join-Path $ReleaseDirectory $name)).Path
$keyFile = (Resolve-Path -LiteralPath $PrivateKeyFile).Path
$work = [IO.Directory]::CreateTempSubdirectory('planb-appcast-')
try {
    & "$PSScriptRoot/Get-WinSparkle.ps1" -OutputDirectory $work.FullName -SigningTool
    $tool = Join-Path $work.FullName 'winsparkle-tool.exe'
    $signature = (& $tool sign --private-key-file $keyFile $installer | Out-String).Trim()
    if ($LASTEXITCODE -ne 0 -or $signature -cnotmatch '^[A-Za-z0-9+/]{86}==$') {
        throw 'WinSparkle did not produce an Ed25519 signature.'
    }
    & $tool verify --public-key $PublicKey --signature $signature $installer
    if ($LASTEXITCODE -ne 0) { throw 'Installer signature does not match the release public key.' }
} finally {
    $work.Delete($true)
}

$releases = 'https://github.com/LuganoPlanB/windows/releases'
$sparkle = 'http://www.andymatuschak.org/xml-namespaces/sparkle'
$publishedAt = [DateTimeOffset]::UtcNow
$releaseDate = $publishedAt.ToString('yyyy-MM-dd', [Globalization.CultureInfo]::InvariantCulture)
$output = [IO.Path]::GetFullPath($OutputPath, (Get-Location).Path)
[void][IO.Directory]::CreateDirectory((Split-Path $output))
$settings = [Xml.XmlWriterSettings]::new()
$settings.Indent = $true
$xml = [Xml.XmlWriter]::Create($output, $settings)
try {
    $xml.WriteStartDocument()
    $xml.WriteStartElement('rss')
    $xml.WriteAttributeString('version', '2.0')
    $xml.WriteAttributeString('xmlns', 'sparkle', $null, $sparkle)
    $xml.WriteStartElement('channel')
    $xml.WriteElementString('title', 'Plan B Windows updates')
    $xml.WriteElementString('link', $releases)
    $xml.WriteElementString('description', 'Stable Plan B Windows releases')
    $xml.WriteStartElement('item')
    $xml.WriteElementString('title', "Plan B Windows $version")
    $xml.WriteElementString('pubDate', $publishedAt.ToString('r'))
    $xml.WriteElementString('sparkle', 'version', $sparkle, $version)
    # WinSparkle displays the item's description inline when no notes URL is set.
    $xml.WriteStartElement('description')
    $xml.WriteCData("<p>Released <strong>$releaseDate (UTC)</strong></p><p><a href=`"$releases/tag/$Tag`">Release notes</a></p>")
    $xml.WriteEndElement()
    $xml.WriteStartElement('enclosure')
    $xml.WriteAttributeString('url', "$releases/download/$Tag/$name")
    $xml.WriteAttributeString('length', [string](Get-Item -LiteralPath $installer).Length)
    $xml.WriteAttributeString('type', 'application/octet-stream')
    $xml.WriteAttributeString('sparkle', 'os', $sparkle, 'windows-x64')
    $xml.WriteAttributeString('sparkle', 'edSignature', $sparkle, $signature)
    $xml.WriteEndDocument()
} finally {
    $xml.Dispose()
}
