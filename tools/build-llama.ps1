# Build KRAFTON's llama.cpp fork (the only llama-server that loads Raon-1 nano) for Windows players: one
# llama-server.exe with the Vulkan backend, no CUDA toolkit and no Visual C++ redistributable needed
# (docs/notes/npc/llama-build.md). Windows PowerShell 5.1 compatible.
# Usage: powershell -File tools/build-llama.ps1 [-Commit <sha>] [-BuildDir <dir>] [-OutDir <dir>] [-Clean] [-Jobs 8]
#                                               [-Glslc <glslc.exe>] [-BuildShaderc]
# Needs: git, Visual Studio 2022 with the C++ tools (its CMake and Ninja are used), Windows SDK, a glslc
# (GLSLC env or -Glslc, else $VULKAN_SDK, else the Android NDK's) and, without $VULKAN_SDK, nothing else:
# the Vulkan and SPIR-V headers are fetched as pinned git checkouts and vulkan-1.lib is made from the exports
# of C:\Windows\System32\vulkan-1.dll. Output: <OutDir>\llama-server.exe plus the licence texts and
# llama-server-build.txt. Exits nonzero on any failure.
param(
    [string]$Commit = "b6626358828007d0140d42399705b73bb7a6444b",
    [string]$BuildDir = "",
    [string]$OutDir = "",
    [switch]$Clean,
    [int]$Jobs = 8,
    [string]$Glslc = $env:GLSLC,
    [switch]$BuildShaderc   # build shaderc (a newer glslc, for the cooperative-matrix shaders) from source into BuildDir
)
$ErrorActionPreference = "Stop"
$DefaultCommit = "b6626358828007d0140d42399705b73bb7a6444b"
$Repo = Split-Path -Parent $PSScriptRoot
$LlamaUrl = "https://github.com/krafton-ai/llama.cpp"
# Khronos headers compiled into ggml-vulkan: the 1.4.363 SDK (Dec 2026), fetched by tag
$VulkanHeadersTag = "vulkan-sdk-1.4.363.0"
$SpirvHeadersTag = "vulkan-sdk-1.4.363.0"
$ShadercTag = "v2026.5"

function Step($m) { Write-Host "==> $m" -ForegroundColor Cyan }
function Fail($m) { throw $m }
function Run { # a native command that must exit 0
    $exe = $args[0]; $rest = @($args | Select-Object -Skip 1)
    & $exe @rest
    if ($LASTEXITCODE -ne 0) { Fail "$exe failed with exit code $LASTEXITCODE" }
}
function Get-Absolute($p, $base) { if ([IO.Path]::IsPathRooted($p)) { $p } else { Join-Path $base $p } }

try {
    # the CRT and the generated shader sources have deep paths; the worktree path alone is ~100 characters
    if (-not $BuildDir) {
        $BuildDir = Join-Path $Repo "test_output\llama\build"
        if ($BuildDir.Length -gt 45) { $BuildDir = Join-Path $env:SystemDrive "ullama"; Write-Host "Long repo path: building in $BuildDir (MAX_PATH)" }
    }
    $BuildDir = [IO.Path]::GetFullPath((Get-Absolute $BuildDir $Repo))
    if (-not $OutDir) { $OutDir = Join-Path $Repo "test_output\llama\windows" }
    $OutDir = [IO.Path]::GetFullPath((Get-Absolute $OutDir $Repo))
    # -Clean deletes only a folder this script made: it carries a marker file written at creation
    $marker = Join-Path $BuildDir ".build-llama-marker"
    if ($Clean -and (Test-Path $BuildDir)) {
        if (-not (Test-Path $marker)) { Fail "-Clean refuses to delete ${BuildDir}: this script did not make it (no .build-llama-marker). Delete it by hand if it is yours." }
        Step "Cleaning $BuildDir"; Remove-Item -Recurse -Force $BuildDir
    }
    New-Item -ItemType Directory -Force $BuildDir | Out-Null
    if (-not (Test-Path $marker)) { Set-Content -Path $marker -Value "made by tools/build-llama.ps1" }
    # other work shares this machine
    [Diagnostics.Process]::GetCurrentProcess().PriorityClass = "BelowNormal"

    # --- Visual Studio: compiler environment, CMake and Ninja ---
    Step "Visual Studio"
    $vswhere = Join-Path ${env:ProgramFiles(x86)} "Microsoft Visual Studio\Installer\vswhere.exe"
    if (-not (Test-Path $vswhere)) { Fail "vswhere.exe not found: install Visual Studio 2022 with the C++ workload" }
    $vs = (& $vswhere -latest -products * -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath | Select-Object -First 1)
    if (-not $vs) { Fail "No Visual Studio with the C++ x64 tools found" }
    $vsYear = (& $vswhere -latest -products * -property catalog_productLineVersion | Select-Object -First 1)
    $vcvars = Join-Path $vs "VC\Auxiliary\Build\vcvars64.bat"
    foreach ($l in (cmd /c "`"$vcvars`" >nul && set")) {
        if ($l -match '^([^=]+)=(.*)$') { [Environment]::SetEnvironmentVariable($Matches[1], $Matches[2], "Process") }
    }
    if (-not (Get-Command cl.exe -ErrorAction SilentlyContinue)) { Fail "cl.exe not on PATH after vcvars64" }
    $cmakeDir = Join-Path $vs "Common7\IDE\CommonExtensions\Microsoft\CMake"
    foreach ($t in "cmake.exe", "ninja.exe") {
        if (-not (Get-Command $t -ErrorAction SilentlyContinue)) {
            $dir = Get-ChildItem $cmakeDir -Recurse -Filter $t -ErrorAction SilentlyContinue | Select-Object -First 1
            if (-not $dir) { Fail "$t not found (Visual Studio's CMake component or PATH)" }
            $env:PATH = "$($dir.DirectoryName);$env:PATH"
        }
    }
    Run cmake --version
    if (-not (Get-Command git.exe -ErrorAction SilentlyContinue)) { Fail "git not found" }

    # --- sources: pinned shallow checkouts ---
    function Get-Source($Url, $Ref, $Dir) {
        if (-not (Test-Path (Join-Path $Dir ".git"))) {
            New-Item -ItemType Directory -Force $Dir | Out-Null
            Run git -C $Dir init -q
            Run git -C $Dir remote add origin $Url
        }
        $isSha = $Ref -match '^[0-9a-f]{40}$'
        $head = (& git -C $Dir rev-parse -q --verify HEAD) | Select-Object -First 1
        if (-not ($isSha -and $head -eq $Ref)) {
            if ($isSha) { Run git -C $Dir fetch -q --depth 1 origin $Ref }
            else { Run git -C $Dir fetch -q --depth 1 --no-tags origin "refs/tags/${Ref}:refs/tags/${Ref}" }
            Run git -C $Dir -c advice.detachedHead=false checkout -q --force $(if ($isSha) { "FETCH_HEAD" } else { $Ref })
        }
        $sha = (& git -C $Dir rev-parse HEAD) | Select-Object -First 1
        Write-Host "  $Url @ $sha"
        return $sha
    }
    Step "Sources"
    $Src = Join-Path $BuildDir "llama.cpp"
    $LlamaSha = Get-Source $LlamaUrl $Commit $Src
    $VkHeaders = Join-Path $BuildDir "Vulkan-Headers"
    $VkSha = Get-Source "https://github.com/KhronosGroup/Vulkan-Headers" $VulkanHeadersTag $VkHeaders
    $SpvHeaders = Join-Path $BuildDir "SPIRV-Headers"
    $SpvSha = Get-Source "https://github.com/KhronosGroup/SPIRV-Headers" $SpirvHeadersTag $SpvHeaders

    # --- Vulkan: headers, import library, glslc ---
    $vkInclude = Join-Path $VkHeaders "include"; $vkLib = Join-Path $BuildDir "vulkan-1.lib"; $sdk = $env:VULKAN_SDK
    if ($sdk -and (Test-Path (Join-Path $sdk "Lib\vulkan-1.lib"))) {
        Step "Using the Vulkan SDK at $sdk"
        $vkInclude = Join-Path $sdk "Include"; $vkLib = Join-Path $sdk "Lib\vulkan-1.lib"
    } else {
        Step "vulkan-1.lib from the exports of the system's vulkan-1.dll"
        $dll = Join-Path $env:windir "System32\vulkan-1.dll"
        if (-not (Test-Path $dll)) { Fail "$dll not found: no Vulkan loader on this machine (install a GPU driver)" }
        $names = foreach ($l in (& dumpbin /nologo /exports $dll)) { if ($l -match '^\s+\d+\s+[0-9A-Fa-f]+\s+[0-9A-Fa-f]{8}\s+(\w+)') { $Matches[1] } }
        if (@($names).Count -lt 100) { Fail "dumpbin listed only $(@($names).Count) exports of vulkan-1.dll" }
        $def = Join-Path $BuildDir "vulkan-1.def"
        Set-Content -Path $def -Encoding ASCII -Value (@("LIBRARY vulkan-1", "EXPORTS") + $names)
        Run lib /nologo "/def:$def" /machine:x64 "/out:$vkLib"
    }
    if (-not (Test-Path (Join-Path $vkInclude "vulkan\vulkan.hpp"))) { Fail "vulkan.hpp not found in $vkInclude" }

    Step "SPIRV-Headers (CMake package)"
    $spvPrefix = Join-Path $BuildDir "spirv-prefix"
    if (-not (Test-Path (Join-Path $spvPrefix "share\cmake\SPIRV-Headers"))) {
        Run cmake -S $SpvHeaders -B (Join-Path $BuildDir "spirv-build") -G Ninja "-DCMAKE_INSTALL_PREFIX=$spvPrefix"
        Run cmake --install (Join-Path $BuildDir "spirv-build")
    }
    # ggml-vulkan includes <spirv/unified1/spirv.hpp> and expects it on the system include path (the Vulkan SDK has it there)
    $env:INCLUDE = "$(Join-Path $spvPrefix 'include');$env:INCLUDE"

    Step "glslc"
    $candidates = @()
    if ($Glslc) { $candidates += $Glslc }
    if ($BuildShaderc) { $candidates += (Join-Path $BuildDir "shaderc-prefix\bin\glslc.exe") }
    if ($sdk) { $candidates += (Join-Path $sdk "Bin\glslc.exe") }
    $candidates += @(Get-ChildItem (Join-Path $env:LOCALAPPDATA "Android\Sdk\ndk\*\shader-tools\windows-x86_64\glslc.exe") -ErrorAction SilentlyContinue | Sort-Object FullName -Descending | ForEach-Object { $_.FullName })
    $glslcCmd = Get-Command glslc.exe -ErrorAction SilentlyContinue
    if ($glslcCmd) { $candidates += $glslcCmd.Source }
    if ($BuildShaderc -and -not (Test-Path (Join-Path $BuildDir "shaderc-prefix\bin\glslc.exe"))) {
        Step "Building shaderc $ShadercTag (needs python)"
        $sc = Join-Path $BuildDir "shaderc"
        Get-Source "https://github.com/google/shaderc" $ShadercTag $sc | Out-Null
        if (-not (Get-Command python.exe -ErrorAction SilentlyContinue)) { Fail "-BuildShaderc needs python on PATH" }
        Run python (Join-Path $sc "utils\git-sync-deps")
        Run cmake -S $sc -B (Join-Path $BuildDir "shaderc-build") -G Ninja -DCMAKE_BUILD_TYPE=Release -DSHADERC_SKIP_TESTS=ON -DSHADERC_SKIP_EXAMPLES=ON `
            -DSHADERC_SKIP_COPYRIGHT_CHECK=ON "-DCMAKE_INSTALL_PREFIX=$(Join-Path $BuildDir 'shaderc-prefix')"
        Run cmake --build (Join-Path $BuildDir "shaderc-build") --target install -j $Jobs
    }
    $glslcExe = $null
    foreach ($c in $candidates) {
        if ($c -and (Test-Path $c)) {
            $out = @(& $c --version); $code = $LASTEXITCODE
            if ($code -eq 0 -and $out.Count -gt 0) { $glslcExe = $c; $glslcVersion = [string]$out[0]; break }
            Write-Host "  skipping $c (does not run)"
        }
    }
    if (-not $glslcExe) { Fail "No working glslc: set GLSLC, pass -Glslc, install the Vulkan SDK or the Android NDK, or use -BuildShaderc" }
    Write-Host "  $glslcExe ($glslcVersion)"

    # --- configure and build ---
    $Bld = Join-Path $BuildDir "build"
    $flags = @(
        "-S", $Src, "-B", $Bld, "-G", "Ninja", "-DCMAKE_BUILD_TYPE=Release", "-DCMAKE_C_COMPILER=cl", "-DCMAKE_CXX_COMPILER=cl",
        # one exe, static C runtime (no VC redistributable), no OpenMP runtime dll
        "-DBUILD_SHARED_LIBS=OFF", "-DCMAKE_POLICY_DEFAULT_CMP0091=NEW", "-DCMAKE_MSVC_RUNTIME_LIBRARY=MultiThreaded", "-DGGML_OPENMP=OFF",
        # any x86-64 PC from 2013 (Haswell) on; no AVX-512
        "-DGGML_NATIVE=OFF", "-DGGML_AVX=ON", "-DGGML_AVX2=ON", "-DGGML_FMA=ON", "-DGGML_F16C=ON", "-DGGML_BMI2=ON", "-DGGML_AVX512=OFF",
        "-DGGML_VULKAN=ON", "-DVulkan_INCLUDE_DIR=$vkInclude", "-DVulkan_LIBRARY=$vkLib", "-DVulkan_GLSLC_EXECUTABLE=$glslcExe",
        "-DCMAKE_PREFIX_PATH=$spvPrefix", "-DGGML_CCACHE=OFF",
        # no web UI, no download or HTTPS support, nothing but the server
        "-DLLAMA_CURL=OFF", "-DLLAMA_OPENSSL=OFF", "-DLLAMA_BUILD_UI=OFF", "-DLLAMA_USE_PREBUILT_UI=OFF",
        "-DLLAMA_BUILD_TESTS=OFF", "-DLLAMA_BUILD_EXAMPLES=OFF", "-DGGML_BUILD_TESTS=OFF", "-DGGML_BUILD_EXAMPLES=OFF"
    )
    Step "Configure"
    $cfgLog = Join-Path $BuildDir "configure.log"
    & cmake @flags | Tee-Object -FilePath $cfgLog
    if ($LASTEXITCODE -ne 0) { Fail "cmake configure failed" }
    $extensions = @(Get-Content $cfgLog | Where-Object { $_ -match "(not )?supported by glslc" } | ForEach-Object { $_ -replace '^-- ', '' })
    Step "Build llama-server ($Jobs jobs, below normal priority)"
    Run cmake --build $Bld --target llama-server -j $Jobs
    $exe = Get-ChildItem $Bld -Recurse -Filter llama-server.exe | Select-Object -First 1
    if (-not $exe) { Fail "llama-server.exe was not built" }

    # --- imports: Windows system DLLs and vulkan-1.dll only ---
    Step "Imports"
    $deps = @()
    foreach ($l in (& dumpbin /nologo /dependents $exe.FullName)) { if ($l -match '^\s+(\S+\.dll)\s*$') { $deps += $Matches[1] } }
    if ($deps.Count -eq 0) { Fail "dumpbin listed no imports" }
    $sys32 = Join-Path $env:windir "System32"; $bad = @()
    foreach ($d in $deps) {
        $isRuntime = $d -match '^(vcruntime|msvcp|vcomp|concrt|msvcr|ucrtbase|api-ms-win-crt|vcamp|libomp|libgomp)'
        if ($d -ieq "vulkan-1.dll") { continue }
        if ($isRuntime -or -not (Test-Path (Join-Path $sys32 $d))) { $bad += $d }
    }
    Write-Host ("  " + ($deps -join ", "))
    if ($bad.Count -gt 0) { Fail "Dependencies that are not Windows system DLLs: $($bad -join ', ')" }

    # --- smoke test: the exe starts and lists its devices ---
    Step "Smoke test"
    $devices = @(& $exe.FullName --list-devices)
    if ($LASTEXITCODE -ne 0) { Fail "llama-server --list-devices exited with $LASTEXITCODE" }
    $devices | ForEach-Object { Write-Host "  $_" }
    if (-not ($devices -match "Vulkan")) { Fail "--list-devices names no Vulkan device (driver missing?)" }

    # --- output ---
    Step "Output $OutDir"
    if (Test-Path $OutDir) { Remove-Item -Recurse -Force $OutDir }
    New-Item -ItemType Directory -Force $OutDir | Out-Null
    Copy-Item $exe.FullName $OutDir
    $lic = New-Object Text.StringBuilder
    function Add-License($title, $text) { [void]$lic.AppendLine(("=" * 78)); [void]$lic.AppendLine($title); [void]$lic.AppendLine(("=" * 78)); [void]$lic.AppendLine($text); [void]$lic.AppendLine() }
    function Read-Text($p) { (Get-Content -Raw -LiteralPath (Join-Path $Src $p)) }
    function Tail-From($p, $marker, $back) { # the licence block at the end of a single-header library
        $lines = Get-Content -LiteralPath (Join-Path $Src $p)
        $i = ($lines | Select-String -SimpleMatch $marker | Select-Object -Last 1).LineNumber - 1 - $back
        if ($i -lt 0) { Fail "Licence marker '$marker' not found in $p" }
        ($lines[$i..($lines.Count - 1)] -join "`n")
    }
    Add-License "llama.cpp / ggml (KRAFTON fork $LlamaUrl, commit $LlamaSha)" (Read-Text "LICENSE")
    Add-License "nlohmann/json" (Read-Text "licenses\LICENSE-jsonhpp")
    Add-License "cpp-httplib" (Read-Text "vendor\cpp-httplib\LICENSE")
    Add-License "stb_image (Sean Barrett), from the end of stb_image.h" (Tail-From "vendor\stb\stb_image.h" "This software is available under 2 licenses" 1)
    Add-License "miniaudio (David Reid), from the end of miniaudio.h" (Tail-From "vendor\miniaudio\miniaudio.h" "ALTERNATIVE 1 - Public Domain" 4)
    Add-License "subprocess.h (sheredom): public domain, as stated at the top of subprocess.h" ((Get-Content -LiteralPath (Join-Path $Src "vendor\sheredom\subprocess.h") -TotalCount 40) -join "`n")
    Add-License "hash: rotate-bits" (Read-Text "vendor\hash\rotate-bits\LICENSE.md")
    Add-License "hash: xxHash" (Read-Text "vendor\hash\xxhash\LICENSE")
    Add-License "hash: SHA-256 (Igor Pavlov)" (Read-Text "vendor\hash\sha256\LICENSE")
    Add-License "hash: SHA-1 (Steve Reid), from the top of sha1.c" ((Get-Content -LiteralPath (Join-Path $Src "vendor\hash\sha1\sha1.c") -TotalCount 4) -join "`n")
    foreach ($f in "LICENSE.md", "LICENSE.txt", "LICENSE") {
        $p = Join-Path $VkHeaders $f
        if (Test-Path $p) { Add-License "Khronos Vulkan-Headers (vulkan.hpp is compiled into ggml-vulkan), $VulkanHeadersTag" (Get-Content -Raw -LiteralPath $p); break }
    }
    # Vulkan-Headers' LICENSE.md only names the licences: the texts are in its LICENSES folder
    foreach ($f in "Apache-2.0.txt", "MIT.txt") {
        $p = Join-Path $VkHeaders "LICENSES\$f"
        if (-not (Test-Path $p)) { Fail "Vulkan-Headers LICENSES\$f not found" }
        Add-License "Khronos Vulkan-Headers: the $($f -replace '\.txt$','') text its LICENSE.md refers to" (Get-Content -Raw -LiteralPath $p)
    }
    $p = Join-Path $SpvHeaders "LICENSE"
    if (Test-Path $p) { Add-License "Khronos SPIRV-Headers (compiled into ggml-vulkan), $SpirvHeadersTag" (Get-Content -Raw -LiteralPath $p) }
    Set-Content -Path (Join-Path $OutDir "LICENSE-llama.cpp.txt") -Encoding UTF8 -Value $lic.ToString()

    $info = @(
        "llama-server for Windows (Vulkan), built by tools/build-llama.ps1 of UnitSportSwitzerland",
        "",
        "Repo:    $LlamaUrl",
        "Commit:  $LlamaSha$(if ($Commit -eq $DefaultCommit) { '  (branch raon-1-nano: adds the raon1nano architecture; MIT)' })",
        "Built:   $((Get-Date).ToUniversalTime().ToString('yyyy-MM-dd HH:mm')) UTC with Visual Studio $vsYear, MSVC $env:VCToolsVersion, Windows SDK $($env:WindowsSDKVersion.TrimEnd('\'))",
        "Options: $((($flags | Where-Object { $_ -like '-D*' -and $_ -notmatch '=.*[\\/]' -and $_ -notmatch '=[A-Za-z]:' }) -join ' '))  (path-valued options left out)",
        "         target llama-server, Release, /MT (static C runtime), GGML_VULKAN backend only (no CUDA, no CPU-variant DLLs)",
        "Vulkan-Headers $VulkanHeadersTag ($VkSha), SPIRV-Headers $SpirvHeadersTag ($SpvSha)",
        "glslc:   $glslcVersion",
        "Shader extensions glslc supports:"
    ) + ($extensions | ForEach-Object { "  $_" }) + @(
        "",
        "Imports: $($deps -join ', ')",
        "Licences of the code in the exe: LICENSE-llama.cpp.txt"
    )
    Set-Content -Path (Join-Path $OutDir "llama-server-build.txt") -Encoding UTF8 -Value $info
    # nothing shipped may name the builder's profile folder (in the text files or baked into the exe)
    $profileDir = $env:USERPROFILE; $userName = Split-Path -Leaf $profileDir
    $latin1 = [Text.Encoding]::GetEncoding(28591)
    foreach ($o in Get-ChildItem $OutDir) {
        $s = $latin1.GetString([IO.File]::ReadAllBytes($o.FullName))
        foreach ($needle in @($profileDir, "Users\$userName", "Users/$userName")) {
            $wide = (($needle.ToCharArray() | ForEach-Object { "$_" }) -join [string][char]0)
            if ($s.IndexOf($needle, [StringComparison]::OrdinalIgnoreCase) -ge 0 -or $s.IndexOf($wide, [StringComparison]::OrdinalIgnoreCase) -ge 0) { Fail "$($o.Name) contains the profile path '$needle'" }
        }
    }
    Get-ChildItem $OutDir | ForEach-Object { Write-Host ("  {0,10:N0}  {1}" -f $_.Length, $_.Name) }
    Step "Done"
    exit 0
} catch {
    Write-Host "ERROR: $($_.Exception.Message)" -ForegroundColor Red
    exit 1
}
