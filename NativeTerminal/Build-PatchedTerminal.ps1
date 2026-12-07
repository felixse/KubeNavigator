[CmdletBinding()]
param(
	[ValidateSet('Debug', 'Release')]
	[string]$Configuration = 'Debug',

	[ValidateSet('x64', 'ARM64')]
	[string]$Platform = 'x64',

	[switch]$SkipPatch
)

$ErrorActionPreference = 'Stop'
$repositoryRoot = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$terminalRoot = Join-Path $repositoryRoot 'external\terminal'
$patchPath = Join-Path $PSScriptRoot 'patches\windows-terminal-swapchain.patch'
$proxyProject = Join-Path $terminalRoot 'src\host\proxy\Host.Proxy.vcxproj'
$controlProject = Join-Path $terminalRoot 'src\cascadia\TerminalControl\dll\TerminalControl.vcxproj'
$runtimePath = Join-Path $terminalRoot "bin\$Platform\$Configuration\Microsoft.Terminal.Control\Microsoft.Terminal.Control.dll"

function Invoke-NativeCommand {
	param(
		[string]$FilePath,
		[string[]]$Arguments
	)

	& $FilePath @Arguments
	if ($LASTEXITCODE -ne 0) {
		throw "Command failed with exit code $LASTEXITCODE`: $FilePath $($Arguments -join ' ')"
	}
}

if (-not (Test-Path (Join-Path $terminalRoot '.git'))) {
	Invoke-NativeCommand 'git' @('-C', $repositoryRoot, 'submodule', 'update', '--init', '--recursive', '--', 'external/terminal')
}

foreach ($path in @($patchPath, $proxyProject, $controlProject)) {
	if (-not (Test-Path $path)) {
		throw "Required native terminal file was not found: $path. Initialize the external/terminal submodule first."
	}
}

if (-not $SkipPatch) {
	$checkOutput = & git -C $terminalRoot apply --check $patchPath 2>&1
	if ($LASTEXITCODE -eq 0) {
		Invoke-NativeCommand 'git' @('-C', $terminalRoot, 'apply', $patchPath)
		Write-Host 'Applied the Windows Terminal composition patch.'
	}
	else {
		& git -C $terminalRoot apply --reverse --check $patchPath *> $null
		if ($LASTEXITCODE -eq 0) {
			Write-Host 'Windows Terminal composition patch is already applied.'
		}
		else {
			throw "The Windows Terminal composition patch could not be applied:`n$($checkOutput -join [Environment]::NewLine)"
		}
	}
}

$vcpkgRoot = Join-Path $terminalRoot 'dep\vcpkg'
$vcpkgExe = Join-Path $vcpkgRoot 'vcpkg.exe'
if (-not (Test-Path $vcpkgExe)) {
	Write-Host 'Bootstrapping vcpkg (required by the Windows Terminal native build, not vendored in the submodule)...'
	if (-not (Test-Path $vcpkgRoot)) {
		Invoke-NativeCommand 'git' @('clone', '--depth', '1', 'https://github.com/microsoft/vcpkg.git', $vcpkgRoot)
	}
	Invoke-NativeCommand (Join-Path $vcpkgRoot 'bootstrap-vcpkg.bat') @()
	if (-not (Test-Path $vcpkgExe)) {
		throw "vcpkg bootstrap did not produce: $vcpkgExe"
	}
}

$vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\vswhere.exe'
if (-not (Test-Path $vswhere)) {
	throw 'Visual Studio with the C++ workload is required. vswhere.exe was not found.'
}

$msbuild = & $vswhere -latest -products * -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -find MSBuild\**\Bin\MSBuild.exe | Select-Object -First 1
if ([string]::IsNullOrWhiteSpace($msbuild) -or -not (Test-Path $msbuild)) {
	throw 'MSBuild with the Visual C++ workload was not found.'
}

$msbuildProperties = @(
	"/p:Configuration=$Configuration",
	"/p:Platform=$Platform",
	"/p:SolutionDir=$terminalRoot\",
	"/p:OpenConsoleDir=$terminalRoot\"
)

Write-Host "Building OpenConsoleProxy ($Platform/$Configuration)..."
$proxyArguments = @($proxyProject, '/t:Build', '/m') + $msbuildProperties
Invoke-NativeCommand -FilePath $msbuild -Arguments $proxyArguments

Write-Host "Building Microsoft.Terminal.Control ($Platform/$Configuration)..."
$controlArguments = @($controlProject, '/t:Build', '/m') + $msbuildProperties
Invoke-NativeCommand -FilePath $msbuild -Arguments $controlArguments

if (-not (Test-Path $runtimePath)) {
	throw "The native terminal runtime was not produced at: $runtimePath"
}

Write-Host "Native terminal runtime is ready: $runtimePath"
