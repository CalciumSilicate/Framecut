param([switch]$Test, [switch]$TestOnly, [switch]$Install, [string]$OutputDir)
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
Set-Location -LiteralPath $root
if($Install -and ($OutputDir -or $TestOnly)){throw 'Use -Install without -OutputDir or -TestOnly.'}
$installDir = Join-Path ([Environment]::GetFolderPath('LocalApplicationData')) 'Programs\Framecut'
$programs = [Environment]::GetFolderPath('Programs')
$env:DOTNET_CLI_TELEMETRY_OPTOUT='1'
$env:DOTNET_NOLOGO='1'
$env:DOTNET_GENERATE_ASPNET_CERTIFICATE='false'
$env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH='false'
$env:DOTNET_CLI_HOME=Join-Path $root '.build\home'
$env:NUGET_PACKAGES=Join-Path $root '.build\packages'
$env:TEMP=Join-Path $root '.build\temp'
$env:TMP=$env:TEMP
$env:LOCALAPPDATA=Join-Path $root '.build\local'
$env:APPDATA=Join-Path $root '.build\roaming'
New-Item -ItemType Directory -Path $env:TEMP,$env:LOCALAPPDATA,$env:APPDATA -Force | Out-Null
if(Test-Path .build/sdk/dotnet.exe){
    $env:DOTNET_ROOT=Join-Path $root '.build\sdk'
    $env:PATH="$env:DOTNET_ROOT;$env:PATH"
}
if(!(Get-Command dotnet -ErrorAction SilentlyContinue)){ throw 'Install the .NET 10 x64 SDK or extract the Windows SDK into .build/sdk.' }

foreach($tool in 'ffmpeg.exe','ffprobe.exe'){
    if(!(Test-Path "engine/$tool")) {Copy-Item -LiteralPath (Get-Command $tool).Source -Destination engine}
}
if(!(Test-Path engine/libmpv-2.dll)){
    $url='https://api.nuget.org/v3-flatcontainer/endpne.libmpv.windows/0.41.0/endpne.libmpv.windows.0.41.0.nupkg'
    Invoke-WebRequest $url -OutFile .build/mpv.zip
    if((Get-FileHash .build/mpv.zip).Hash -ne '99811FA17D8D14C64C5F35A230D8F77FAAB63AAA85097F67D272F781E677C252'){throw 'Unexpected libmpv package hash'}
    tar.exe -xf .build/mpv.zip -C .build build/x64/libmpv-2.dll
    if($LASTEXITCODE){throw 'Failed to extract libmpv'}
    Copy-Item .build/build/x64/libmpv-2.dll engine/
}

if($Test -or $TestOnly){
    & ./engine/ffmpeg.exe -loglevel error -y -f lavfi -i "sine=f=440:d=1.5" -f lavfi -i "sine=f=990:d=2.0" -filter_complex "[0:a][1:a]concat=n=2:v=0:a=1" .build/tone.wav
    if($LASTEXITCODE){throw 'Audio fixture failed'}
    $signal='sin(2*PI*500*t)*if(lt(t,1),0,if(lt(t,2),0.04,if(lt(t,3),0.4,if(between(t,3.4,3.404),0.9,0))))'
    & ./engine/ffmpeg.exe -loglevel error -y -f lavfi -i "aevalsrc='$signal|-1*$signal':s=16000:d=4" .build/levels.wav
    if($LASTEXITCODE){throw 'Waveform fixture failed'}
    & ./engine/ffmpeg.exe -loglevel error -y -f lavfi -i "testsrc2=duration=5:size=640x360:rate=30" -an -c:v libx264 -preset veryfast .build/silent.mp4
    if($LASTEXITCODE){throw 'Video fixture failed'}
    dotnet build Framecut.csproj -c Release -r win-x64 --self-contained -p:Smoke=true -p:OutputPath=.build/smoke/ -p:AppendTargetFrameworkToOutputPath=false -p:AppendRuntimeIdentifierToOutputPath=false
    if($LASTEXITCODE){throw 'Test build failed'}
    $env:FRAMECUT_TEST=$root
    $proc=Start-Process -FilePath .build/smoke/Framecut.SmokeTests.exe -WorkingDirectory $root -WindowStyle Hidden -PassThru -RedirectStandardOutput .build/test-stdout.txt -RedirectStandardError .build/test-stderr.txt
    if(-not $proc.WaitForExit(120000)){$proc.Kill();throw 'Test timeout'}
    Get-Content .build/test-stderr.txt,.build/report.txt -Encoding UTF8
    if($proc.ExitCode -ne 0 -or !(Select-String -Quiet -Path .build/report.txt -Pattern 'ALL PASSED')){throw 'Editor tests failed'}
    if($TestOnly){return}
}

$package = !$OutputDir
if($package){$OutputDir=Join-Path $root '.build\package\Framecut'}
dotnet publish Framecut.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=false -p:EnableCompressionInSingleFile=true -p:DebugType=None -o $OutputDir
if($LASTEXITCODE){throw 'Publish failed'}
if(!$package){return}

# Package only the publish output. Exports and recovery data from older releases
# must never end up in either the ZIP or a fresh installation.
$release=Join-Path $root 'release'
[IO.Directory]::CreateDirectory($release) | Out-Null
$zip=Join-Path $release 'Framecut-win-x64.zip'
$tempZip="$zip.$([guid]::NewGuid().ToString('N')).tmp"
[IO.Compression.ZipFile]::CreateFromDirectory($OutputDir,$tempZip,[IO.Compression.CompressionLevel]::Fastest,$true)
[IO.File]::Move($tempZip,$zip,$true)
Set-Content -LiteralPath (Join-Path $release 'Framecut-win-x64.sha256') -Encoding ascii -Value "$((Get-FileHash -LiteralPath $zip).Hash)  Framecut-win-x64.zip"
Write-Output "Packaged $zip"
if($Install){
    # Create files under the user's Programs folder. A directly launched copy in
    # a Low mandatory-label workspace cannot access normal desktop destinations.
    [IO.Directory]::CreateDirectory($installDir) | Out-Null
    foreach($file in Get-ChildItem -LiteralPath $OutputDir -Recurse -File){
        $dest=Join-Path $installDir ([IO.Path]::GetRelativePath($OutputDir,$file.FullName))
        [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($dest)) | Out-Null
        if([IO.File]::Exists($dest) -and (Get-FileHash -LiteralPath $dest).Hash -eq (Get-FileHash -LiteralPath $file.FullName).Hash){continue}
        $temp="$dest.$([guid]::NewGuid().ToString('N')).tmp"
        [IO.File]::Copy($file.FullName,$temp)
        # Keep a running editor and its unsaved undo history alive. Windows can
        # rename a mapped executable even when it refuses to overwrite it.
        if($dest -eq (Join-Path $installDir 'Framecut.exe') -and
            (Get-Process -Name Framecut -ErrorAction SilentlyContinue | Where-Object Path -eq $dest)){
            $backup=Join-Path $installDir "Framecut-$([guid]::NewGuid().ToString('N')).bak"
            [IO.File]::Move($dest,$backup)
            try{[IO.File]::Move($temp,$dest)}
            catch{
                if(![IO.File]::Exists($dest)){[IO.File]::Move($backup,$dest)}
                throw
            }
            Write-Output "Updated for next launch, leaving the open editor running. Previous file: $backup"
        }
        else{[IO.File]::Move($temp,$dest,$true)}
    }
    $shell=New-Object -ComObject WScript.Shell
    foreach($folder in @($programs,(Join-Path $release 'Framecut'))){
        [IO.Directory]::CreateDirectory($folder) | Out-Null
        $link=$shell.CreateShortcut((Join-Path $folder 'Framecut.lnk'))
        $link.TargetPath=Join-Path $installDir 'Framecut.exe'
        $link.Arguments=''
        $link.WorkingDirectory=$installDir
        $link.IconLocation="$($link.TargetPath),0"
        $link.Description='Framecut'
        $link.Save()
    }
    Write-Output "Installed $installDir"
}
# Keep desktop search from indexing extra launchable copies in the build tree.
[IO.File]::Move((Join-Path $OutputDir 'Framecut.exe'),(Join-Path $root '.build\portable.payload'),$true)
$apphost=Join-Path $root 'bin\Release\net10.0-windows\win-x64\Framecut.exe'
if([IO.File]::Exists($apphost)){[IO.File]::Move($apphost,(Join-Path $root '.build\intermediate.apphost'),$true)}
