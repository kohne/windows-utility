# 配布用の 2 種類を dist\ に作る（.NET 10 SDK が必要）。Windows でも Linux の pwsh でも動く。
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$app = Join-Path $root 'src/SshKeyManager.App'
$common = '-c', 'Release', '-r', 'win-x64', '-p:PublishSingleFile=true', '-p:DebugType=none', '-p:IncludeNativeLibrariesForSelfExtract=true'
dotnet publish $app @common --self-contained true -p:EnableCompressionInSingleFile=true -o (Join-Path $root 'dist/full')
if ($LASTEXITCODE) { exit $LASTEXITCODE }
dotnet publish $app @common --self-contained false -o (Join-Path $root 'dist/small')
exit $LASTEXITCODE
