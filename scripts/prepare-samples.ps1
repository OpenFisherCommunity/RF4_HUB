#Requires -Version 7.2
# Build upstream examples and the Hub portrait mod against the same pinned API.
[CmdletBinding()]
param([string]$Archive)
$ErrorActionPreference='Stop'
$repo = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$baseline = ([xml](Get-Content -Raw -LiteralPath (Join-Path $repo 'integrations/OfcmBaseline.props'))).Project.PropertyGroup
$pin = $baseline.OfcmCommit
$expected = $baseline.OfcmSourceSha256
if ($pin -cnotmatch '^[a-f0-9]{40}$' -or $expected -cnotmatch '^[a-f0-9]{64}$') { throw 'Invalid OFCM source pin' }
$root = Join-Path $repo "artifacts/ofcm-samples/$pin"
# Keep MSBuild paths short even inside a nested checkout. Only the cache needs the full pin.
$stage = Join-Path $repo ('artifacts/s/' + [guid]::NewGuid().ToString('N').Substring(0,12))
[void][IO.Directory]::CreateDirectory($root)
[void][IO.Directory]::CreateDirectory($stage)
if (!$Archive) {
    $Archive = Join-Path $root 'source.zip'
    if (!(Test-Path -LiteralPath $Archive -PathType Leaf)) {
        $temp = Join-Path $stage 'source.zip'
        Invoke-WebRequest "https://codeload.github.com/OpenFisherCommunity/OFCM/zip/$pin" -OutFile $temp -MaximumRetryCount 2
        if ((Get-FileHash -LiteralPath $temp).Hash -ne $expected) { throw 'Unexpected OFCM source digest' }
        [IO.File]::Move($temp, $Archive)
    }
}
if ((Get-FileHash -LiteralPath $Archive).Hash -ne $expected) { throw 'Unexpected OFCM source digest' }
[IO.Compression.ZipFile]::ExtractToDirectory((Resolve-Path -LiteralPath $Archive).Path,$stage)
$extracted = Get-Item -LiteralPath (Join-Path $stage "OFCM-$pin")
if ($extracted.Parent.FullName -ne $stage -or ($extracted.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
    throw 'Unexpected sample directory'
}
$src = (Rename-Item -LiteralPath $extracted.FullName -NewName 'src' -PassThru).FullName
# Only patch the verified archive until the pinned upstream includes samples 1.0.1.
$patch = Join-Path $PSScriptRoot 'samples-1.0.1.patch'
$relative = [IO.Path]::GetRelativePath($repo, $src).Replace('\', '/')
git -C $repo apply --directory=$relative --whitespace=nowarn $patch
if ($LASTEXITCODE) { throw 'Sample patch does not match the verified OFCM source' }
$spec = [ordered]@{
    RemoteShopSample = 'community.ofcm.remote-shop'
    MapTeleportSample = 'community.ofcm.map-teleport'
    SkipIntro = 'community.ofcm.skip-intro'
    LocalPortrait = 'community.rf4hub.local-portrait'
}
$catalog = Get-Content -LiteralPath (Join-Path $repo 'catalog/mods/community.json') -Raw | ConvertFrom-Json
Push-Location $repo
try {
    foreach ($project in $spec.Keys) {
        $name = "Rf4.Ofcm.$project"
        $proj = Join-Path $src "client/samples/$name"
        if ($project -eq 'LocalPortrait') {
            [void][IO.Directory]::CreateDirectory($proj)
            foreach ($file in @('mod.json', 'PortraitFile.cs', 'PortraitMod.cs', 'UnityPortrait.cs', "$name.csproj")) {
                Copy-Item -LiteralPath (Join-Path $repo "mods/LocalPortrait/$file") -Destination $proj
            }
        }
        $entry = $catalog | Where-Object id -CEQ $spec[$project]
        $mod = Get-Content -LiteralPath (Join-Path $proj 'mod.json') -Raw | ConvertFrom-Json
        if (!$entry -or $mod.id -cne $entry.id -or $mod.version -ne $entry.version -or
            $mod.apiVersion -ne $entry.apiVersion -or $mod.client.entry -cne "$name.dll") {
            throw "OFCM manifest mismatch: $name"
        }
        dotnet build "$proj/$name.csproj" -c Release -p:ImportDirectoryBuildProps=false -p:DebugType=None -p:NuGetAudit=false -p:ContinuousIntegrationBuild=true -v:q
        if ($LASTEXITCODE) { throw "Build failed: $name" }
        $output = Join-Path $proj 'bin/Release/net6.0'
        $zipName = "$($mod.id)-$($mod.version).zip"
        $zip = [IO.Compression.ZipFile]::Open((Join-Path $stage $zipName),'Create')
        try {
            $files = @('mod.json', $mod.client.entry) + @($mod.client.contentFiles)
            if ($mod.server.enabled) { $files += @($mod.server.contentFiles) }
            foreach ($file in ($files | Select-Object -Unique)) {
                if ($file -cne $mod.client.entry -and $file -cne 'mod.json' -and
                    $file -cnotmatch '^(server/)?content/[\w-]+\.json$') { throw "Unexpected asset: $file" }
                $item = $zip.CreateEntry($file)
                $item.LastWriteTime = [DateTimeOffset]'2000-01-01T00:00:00Z'
                $stream = $item.Open()
                try { $stream.Write([IO.File]::ReadAllBytes((Join-Path $output $file))) } finally { $stream.Dispose() }
            }
        } finally { $zip.Dispose() }
        [IO.File]::Move((Join-Path $stage $zipName),(Join-Path $root $zipName),$true)
        Write-Host "Bundled: $zipName"
    }
    Copy-Item -LiteralPath (Join-Path $src 'LICENSE') -Destination (Join-Path $root 'OFCM-license.txt') -Force
    # Run the same source validation used by the player's build, including the client API.
    dotnet run --project tests/Hub.Checks.csproj -p:RestoreLockedMode=true -p:RequireBundledSamples=true -- baseline-check $src
    if ($LASTEXITCODE) { throw 'OFCM baseline or embedded samples failed validation' }
} finally { Pop-Location }
