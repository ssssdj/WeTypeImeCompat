param([string]$Version)
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
Set-Location "$PSScriptRoot/.."
$name = 'WeTypeImeCompat'
$project = "source/$name.csproj"
$default = ([xml](Get-Content $project -Raw)).Project.PropertyGroup.Version
if (!$Version) { $Version = $default }
if ($Version -cnotmatch '^(0|[1-9][0-9]{0,4})(\.(0|[1-9][0-9]{0,4})){3}$' -or
    ($Version.Split('.') | Where-Object { [int]$_ -gt 65534 }) -or [version]$Version -lt [version]$default) {
    throw "Invalid version or below project baseline $default"
}
dotnet restore $project --locked-mode "-p:Version=$Version"
dotnet build $project -c Release --no-restore "-p:Version=$Version"
dotnet run --project tests/Migration.csproj -c Release
$out = 'source/bin/Release'
$zip = "$out/$name/latest.zip"
$archive = [IO.Compression.ZipFile]::OpenRead((Resolve-Path $zip).Path)
try {
    $files = @($archive.Entries.FullName | Sort-Object)
    if (($files -join ',') -cne "$name.dll,$name.json") { throw "Unexpected ZIP entries: $files" }
    foreach ($file in $files) {
        $stream = $archive.GetEntry($file).Open()
        try {
            if ((Get-FileHash -InputStream $stream).Hash -ne (Get-FileHash "$out/$file").Hash) {
                throw "ZIP mismatch: $file"
            }
        } finally { $stream.Dispose() }
    }
} finally { $archive.Dispose() }
$dll = Get-Item "$out/$name.dll"
$assembly = [Reflection.AssemblyName]::GetAssemblyName($dll.FullName)
$bytes = [IO.File]::ReadAllBytes($dll.FullName)
if ([BitConverter]::ToUInt16($bytes, [BitConverter]::ToInt32($bytes,60)+4) -ne 0x8664 -or
    $assembly.Name -cne $name -or $assembly.Version.ToString() -ne $Version -or
    $dll.VersionInfo.FileVersion -ne $Version -or $dll.VersionInfo.ProductVersion -ne $Version) {
    throw "DLL architecture, name or version mismatch"
}
$m = Get-Content "$out/$name.json" -Raw | ConvertFrom-Json
if ($m.InternalName -cne $name -or $m.AssemblyVersion -ne $Version -or $m.DalamudApiLevel -ne 15 -or
    $m.Name -cne 'WeType IME Compat' -or $m.Author -cne 'ssssdj' -or $m.ApplicableVersion -ne 'any' -or
    $m.RepoUrl -cne "https://github.com/ssssdj/$name" -or !$m.Punchline -or !$m.Description) {
    throw 'Manifest mismatch'
}
New-Item -Force -ItemType Directory artifacts | Out-Null
Copy-Item $zip "artifacts/$name-v$Version.zip"
Get-FileHash "artifacts/$name-v$Version.zip" | Format-List
