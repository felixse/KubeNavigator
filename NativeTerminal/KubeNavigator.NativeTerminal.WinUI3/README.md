# KubeNavigator.NativeTerminal.WinUI3

A small WinUI 3 hosting adapter for the Windows Terminal renderer used by KubeNavigator.

The project intentionally contains only the public `TerminalControl`, its internal `CompositionTerminalContainer`, the native interop declarations, terminal connection/theme contracts, and this documentation. Win32 declarations are kept local in `NativeMethods.cs`; no generated CsWin32 surface or general-purpose dispatcher helper is required.

The Windows Terminal source is pinned as the repository submodule at `external/terminal`. The adapter owns the WinUI 3 `SwapChainPanel` host; terminal contracts and native interop definitions are sourced from the pinned Terminal tree.

After initializing the submodule, apply the repository-owned composition patch with `git -C external\terminal apply ..\..\NativeTerminal\patches\windows-terminal-swapchain.patch`. This keeps the required native changes reproducible without depending on an unpublished submodule commit. The patch is applied by `NativeTerminal\Build-PatchedTerminal.ps1`; it detects an already-applied patch and does not apply it twice.

Build the patched runtime from a PowerShell prompt at the repository root:

```powershell
powershell -ExecutionPolicy Bypass -File .\NativeTerminal\Build-PatchedTerminal.ps1 -Platform x64 -Configuration Debug
```

The script initializes the `external/terminal` submodule when necessary, applies the patch, bootstraps `vcpkg` into `external\terminal\dep\vcpkg` if it is not already present (Windows Terminal's native projects require vcpkg manifest mode and it is not vendored in the submodule or shipped with Visual Studio's command-line MSBuild), locates MSBuild through Visual Studio's `vswhere.exe`, builds `Host.Proxy.vcxproj` first to generate the proxy IDL outputs, and then builds `TerminalControl.vcxproj`. It verifies that `external\terminal\bin\<platform>\<configuration>\Microsoft.Terminal.Control\Microsoft.Terminal.Control.dll` was produced.

The same flow can be requested while building this adapter without running the script manually:

```powershell
dotnet build .\NativeTerminal\KubeNavigator.NativeTerminal.WinUI3\KubeNavigator.NativeTerminal.WinUI3.csproj -p:Platform=x64 -p:Configuration=Debug -p:BuildPatchedTerminalRuntime=true
```

The MSBuild property is opt-in because compiling the Windows Terminal native projects is expensive. A normal adapter or application build only checks for the already-built runtime and copies it to the output directory. The runtime must export `CreateCompositionTerminal`, `TerminalRegisterSwapChainCallback`, and `TerminalGetSwapChainHandle`.

`TerminalControl.FocusTerminal()` transfers keyboard focus to the hosted terminal. The application owns terminal theme selection and passes the resulting Windows Terminal 16-color palette to `TerminalControl.SetTheme(...)`.

KubeNavigator requires this patched runtime to build and run; it is the sole terminal implementation and there is no WebView2/xterm.js fallback. The `ValidateTerminalNativeRuntime` MSBuild target fails the build if the runtime DLL is missing. The incompatible `CI.Microsoft.Terminal.Wpf` runtime is intentionally not used as a fallback.
