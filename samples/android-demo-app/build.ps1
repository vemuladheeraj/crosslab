param(
    [string]$SdkRoot = $(if ($env:ANDROID_SDK_ROOT) { $env:ANDROID_SDK_ROOT } elseif ($env:ANDROID_HOME) { $env:ANDROID_HOME } else { "D:\Android\Sdk" }),
    [string]$OutputDir = (Join-Path $PSScriptRoot "dist")
)

$ErrorActionPreference = "Stop"

$buildTools = Get-ChildItem (Join-Path $SdkRoot "build-tools") -Directory | Sort-Object Name -Descending | Select-Object -First 1
if (-not $buildTools) { throw "No Android build-tools found under $SdkRoot" }
$platform = Get-ChildItem (Join-Path $SdkRoot "platforms") -Directory | Sort-Object Name -Descending | Select-Object -First 1
if (-not $platform) { throw "No Android platform jar found under $SdkRoot" }

$androidJar = Join-Path $platform.FullName "android.jar"
$aapt2 = Join-Path $buildTools.FullName "aapt2.exe"
$d8 = Join-Path $buildTools.FullName "d8.bat"
$zipalign = Join-Path $buildTools.FullName "zipalign.exe"
$apksigner = Join-Path $buildTools.FullName "apksigner.bat"

$javaHome = $env:JAVA_HOME
$javac = if ($javaHome) { Join-Path $javaHome "bin\javac.exe" } else { "javac" }
$jar = if ($javaHome) { Join-Path $javaHome "bin\jar.exe" } else { "jar" }
$keytool = if ($javaHome) { Join-Path $javaHome "bin\keytool.exe" } else { "keytool" }

$work = Join-Path $OutputDir "work"
if (Test-Path $work) { Remove-Item $work -Recurse -Force }
New-Item -ItemType Directory -Path $work, (Join-Path $work "classes"), (Join-Path $work "dex") -Force | Out-Null

Write-Host "Using build-tools $($buildTools.Name) and platform $($platform.Name)"

# 1. Link manifest into base APK
$unaligned = Join-Path $work "unaligned.apk"
& $aapt2 link -o $unaligned -I $androidJar --manifest (Join-Path $PSScriptRoot "AndroidManifest.xml") --auto-add-overlay
if ($LASTEXITCODE -ne 0) { throw "aapt2 link failed" }

# 2. Compile Java source to bytecode (release 8 for broad DEX compatibility)
$javaFile = Join-Path $PSScriptRoot "src\com\crosslab\demo\MainActivity.java"
& $javac --release 8 -cp $androidJar -d (Join-Path $work "classes") $javaFile
if ($LASTEXITCODE -ne 0) { throw "javac failed" }

# 3. Convert classes to classes.dex
$classFiles = Get-ChildItem (Join-Path $work "classes") -Recurse -Filter "*.class" | Select-Object -ExpandProperty FullName
& $d8 --lib $androidJar --output (Join-Path $work "dex") @classFiles
if ($LASTEXITCODE -ne 0) { throw "d8 failed" }

# 4. Add classes.dex into APK
& $jar uf $unaligned -C (Join-Path $work "dex") classes.dex
if ($LASTEXITCODE -ne 0) { throw "jar uf failed" }

# 5. Zipalign
$aligned = Join-Path $work "aligned.apk"
& $zipalign -f -p 4 $unaligned $aligned
if ($LASTEXITCODE -ne 0) { throw "zipalign failed" }

# 6. Generate debug signing key and sign APK
$keystore = Join-Path $work "debug.jks"
& $keytool -genkeypair -v -keystore $keystore -storepass android -alias crosslabdebug -keypass android -keyalg RSA -keysize 2048 -validity 365 -dname "CN=CrossLab Demo,O=CrossLab,C=US" | Out-Null
if ($LASTEXITCODE -ne 0) { throw "keytool failed" }

$finalApk = Join-Path $OutputDir "crosslab-demo.apk"
& $apksigner sign --ks $keystore --ks-pass pass:android --key-pass pass:android --out $finalApk $aligned
if ($LASTEXITCODE -ne 0) { throw "apksigner failed" }

Write-Host "Built and signed: $finalApk"
