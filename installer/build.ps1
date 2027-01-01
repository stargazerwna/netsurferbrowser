# Builds the installer and everything that goes on the web site, into dist\upload:
#   browser\download\netsurfer4setup.exe   the installer
#   browser\download\netsurfer4web.exe    a small installer that downloads the big one, for the old AutoUpdate: that freezes for minutes on a big file
#   browser\updchk.ndf                     what AutoUpdate of NetSurfer III reads
#   browser\netsurfer4.json                what AutoUpdate of NetSurfer 4 reads
#   browser\support\extra\index.html       shown in the WebInfo panel of NetSurfer III
# The version comes from Directory.Build.props. Needs the .NET 10 SDK, and the C# compiler that is part of Windows.
# NetSurfer CipherSeal is included since 4.1.0, approved by its owner. Its source stays private.
# -SmallOnly makes only the small installer and updchk.ndf again, and leaves a big installer that is already published as it is.
# -Preview builds into dist\preview\<version>, so that dist\upload stays what is published.
param([switch]$SmallOnly, [switch]$Preview)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$version = ([xml](Get-Content (Join-Path $root 'Directory.Build.props') -Encoding UTF8)).Project.PropertyGroup.Version
$out = Join-Path $root $(if ($Preview) { "dist\preview\$version" } else { 'dist\upload\browser' })
$work = Join-Path ([IO.Path]::GetTempPath()) ('nssetup-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Force $work, $out | Out-Null
if (!(Test-Path (Join-Path $root 'src\NetSurfer\Extensions\cipherseal.zip'))) { Write-Warning 'cipherseal.zip is missing: this installer will not include NetSurfer CipherSeal' }
try {
    if (!$SmallOnly) {
    & dotnet publish (Join-Path $root 'src\NetSurfer') -c Release -o "$work\pub" --nologo -v q
    if ($LASTEXITCODE) { throw 'dotnet publish failed' }
    }

    # The compiler wants the texts in files, with the version filled in.
    [IO.File]::WriteAllText("$work\Setup.cs", [IO.File]::ReadAllText("$PSScriptRoot\Setup.cs").Replace('@VERSION@', "$version.0"), [Text.Encoding]::UTF8)
    [IO.File]::WriteAllText("$work\License.txt", (([IO.File]::ReadAllText("$root\LICENSE.md") + "`n`n" + [IO.File]::ReadAllText("$root\THIRD-PARTY-NOTICES.txt")) -replace "`r?`n", "`r`n"), [Text.Encoding]::UTF8)
    $csc = "$env:windir\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
    $assets = Join-Path $root 'src\NetSurfer\Assets'
    $common = '/nologo', '/target:winexe', '/platform:anycpu', '/optimize+', '/warnaserror+', "/win32icon:$assets\netsurfer.ico", "/win32manifest:$PSScriptRoot\setup.manifest",
        "/resource:$assets\logo.png,logo.png", '/r:System.Windows.Forms.dll', '/r:System.Drawing.dll', '/r:System.Core.dll'
    if (!$SmallOnly) {
    & $csc $common "/out:$work\uninstall.exe" "$work\Setup.cs"
    if ($LASTEXITCODE) { throw 'The uninstaller did not compile' }
    & $csc $common "/resource:$work\pub\NetSurfer.exe,NetSurfer.exe" "/resource:$work\uninstall.exe,uninstall.exe" "/resource:$work\License.txt,License.txt" "/out:$work\netsurfer4setup.exe" "$work\Setup.cs"
    if ($LASTEXITCODE) { throw 'The installer did not compile' }

    New-Item -ItemType Directory -Force "$out\download", "$out\support\extra" | Out-Null
    Copy-Item "$work\netsurfer4setup.exe" "$out\download" -Force
    }
    $setup = "$out\download\netsurfer4setup.exe"
    if ((Get-Item $setup).VersionInfo.FileVersion -ne "$version.0") { throw "The big installer is not version $version" }
    [IO.File]::WriteAllText("$work\online", 'online')
    $web = "$out\download\netsurfer4web.exe"
    & $csc $common "/resource:$work\online,online" "/out:$web" "$work\Setup.cs"
    if ($LASTEXITCODE) { throw 'The small installer did not compile' }
    Copy-Item "$PSScriptRoot\notice.html" "$out\support\extra\index.html" -Force
    $pages = if ($Preview) { $out } else { Join-Path $root 'dist\upload' }
    Copy-Item "$PSScriptRoot\donate" $pages -Recurse -Force   # goes to /donate/
    Copy-Item "$PSScriptRoot\4" $pages -Recurse -Force   # goes to /4/
    Copy-Item "$PSScriptRoot\home" $pages -Recurse -Force   # its index.html is the home page of the site

    Add-Type 'public static class Crc { public static string Of(byte[] d) { var t = new uint[256]; for (uint i = 0; i < 256; i++) { uint c = i; for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320 ^ (c >> 1) : c >> 1; t[i] = c; } uint r = 0xFFFFFFFF; foreach (byte b in d) r = t[(r ^ b) & 255] ^ (r >> 8); return (~r).ToString("X8"); } }'
    $v = [Version]$version
    # The old program compares 3.00.0000 with this, and refuses the file unless "size" is the length of this file itself.
    $ndf = [IO.File]::ReadAllText("$PSScriptRoot\updchk.txt").Replace("`r", '').Replace("`n", "`r`n").
        Replace('@VERSION@', ('{0}.{1:00}.{2:0000}' -f $v.Major, $v.Minor, $v.Build)).Replace('@CRC@', [Crc]::Of([IO.File]::ReadAllBytes($web))).
        Replace('@DATE@', (Get-Date).ToString('MMMM d, yyyy', [Globalization.CultureInfo]::InvariantCulture))
    $ndf = $ndf.Replace('@SIZE@', ($ndf.Length - 6 + 3).ToString())
    if ($ndf.Length -lt 100 -or $ndf.Length -gt 999) { throw 'updchk.ndf has a size that does not have three digits' }
    [IO.File]::WriteAllText("$out\updchk.ndf", $ndf, [Text.Encoding]::ASCII)
    # Cloudflare keeps an .exe for hours. A part of the hash in the address makes every new installer a new file for it, also with the same version.
    $hash = (Get-FileHash $setup -Algorithm SHA256).Hash
    $json = [ordered]@{ version = "$version"; url = "https://netsurferbrowser.com/browser/download/netsurfer4setup.exe?v=$version-$($hash.Substring(0, 8))"; sha256 = $hash }
    [IO.File]::WriteAllText("$out\netsurfer4.json", ($json | ConvertTo-Json), [Text.Encoding]::ASCII)
    "Ready to upload, version ${version}: $out"
}
finally { Remove-Item $work -Recurse -Force }
