# Build a per-user installer from the exact, tested portable archive.
#Requires -Version 7
$ErrorActionPreference = 'Stop'
$root = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$release = Join-Path $root 'release'
$tools = Join-Path $root '.build/publish-tools'
$version = ([xml](Get-Content -Raw -LiteralPath (Join-Path $root 'Framecut.csproj'))).Project.PropertyGroup.Version | Where-Object { $_ }
$zip = Join-Path $release 'Framecut-win-x64.zip'
$expected = (Get-Content -Raw -LiteralPath (Join-Path $release 'Framecut-win-x64.sha256')).Split(' ')[0]
if((Get-FileHash -LiteralPath $zip).Hash -ne $expected){throw 'Portable archive checksum mismatch.'}
[IO.Directory]::CreateDirectory($tools) | Out-Null

function Get-CompilerResource([string]$File,[string]$Url,[string]$Sha256) {
    $path = Join-Path $tools $File
    if(![IO.File]::Exists($path)){Invoke-WebRequest -Uri $Url -OutFile $path}
    if((Get-FileHash -LiteralPath $path).Hash -ne $Sha256){throw "Checksum mismatch: $File"}
    return $path
}
$package = Get-CompilerResource 'tools.innosetup.6.7.3.nupkg' 'https://api.nuget.org/v3-flatcontainer/tools.innosetup/6.7.3/tools.innosetup.6.7.3.nupkg' 'F780898E402FF80612CC8D9FCB8C6E02932BD1CB4C900FFDAA31F9341CFB49F4'
$messages = Get-CompilerResource 'ChineseSimplified.isl' 'https://raw.githubusercontent.com/jrsoftware/issrc/is-6_7_3/Files/Languages/Unofficial/ChineseSimplified.isl' '7D544B9BB1D142CFA11F2E5D3CC8ABE2E55F8E066C5124E3772675AA236E1278'
$compiler = Join-Path $tools 'inno'
[IO.Compression.ZipFile]::ExtractToDirectory($package,$compiler,$true)
$staging = Join-Path $root ('.build/setup-'+[guid]::NewGuid().ToString('N'))
try {
    [IO.Compression.ZipFile]::ExtractToDirectory($zip,$staging)
    $payload = Join-Path $staging 'Framecut'
    $binary = Get-Item -LiteralPath (Join-Path $payload 'Framecut.exe')
    if($binary.VersionInfo.ProductVersion.Split('+')[0] -ne $version){throw 'Build the matching portable version first.'}
    & (Join-Path $compiler 'tools/ISCC.exe') '/Qp' "/DReleaseVersion=$version" "/DPayload=$payload" "/DChineseMessages=$messages" (Join-Path $PSScriptRoot 'Framecut.iss')
    if($LASTEXITCODE){throw 'Inno Setup compilation failed.'}
    $setup = Join-Path $release "Framecut-$version-win-x64-Setup.exe"
    @($setup,$zip) | ForEach-Object {
        "$((Get-FileHash -LiteralPath $_).Hash.ToLowerInvariant())  $([IO.Path]::GetFileName($_))"
    } | Set-Content -Encoding ascii -LiteralPath (Join-Path $release 'SHA256SUMS.txt')
    Write-Output "Created $setup"
}
finally {
    $dir = Get-Item -LiteralPath $staging -ErrorAction SilentlyContinue
    if($dir -and $dir.Parent.FullName -eq (Join-Path $root '.build') -and $dir.Name -match '^setup-[a-f0-9]{32}$' -and !$dir.LinkType) {
        Remove-Item -LiteralPath $dir.FullName -Recurse -Force
    }
}
