@echo off
rem Builds phone\bin\SunyxRemote.apk, the Android app, without Gradle: the Android SDK's own tools and a JDK.
rem native\build.cmd runs this first, so Sunyx Remote can offer the app for download. Without the Android SDK or
rem a JDK it skips the app and says so (the rest of Sunyx still builds).
rem Signed with the Android debug key in %USERPROFILE%\.android\debug.keystore (made by Android Studio or the
rem SDK tools), so a new build installs over the old one and keeps the paired laptops.
setlocal enabledelayedexpansion
cd /d "%~dp0"

set "SDK=%ANDROID_HOME%"
if not defined SDK set "SDK=%LOCALAPPDATA%\Android\Sdk"
set "BT="
for /f "delims=" %%V in ('dir /b /ad /o-n "%SDK%\build-tools" 2^>nul') do if not defined BT set "BT=%SDK%\build-tools\%%V"
set "JAR="
for /f "delims=" %%P in ('dir /b /ad /o-n "%SDK%\platforms" 2^>nul') do if not defined JAR if exist "%SDK%\platforms\%%P\android.jar" set "JAR=%SDK%\platforms\%%P\android.jar"
set "JDK=%JAVA_HOME%"
if not defined JDK for /f "delims=" %%J in ('dir /b /ad /o-n "%USERPROFILE%\.jdks" 2^>nul') do if not defined JDK set "JDK=%USERPROFILE%\.jdks\%%J"
set "KEY=%USERPROFILE%\.android\debug.keystore"

if not defined BT goto :nosdk
if not defined JAR goto :nosdk
if not exist "%JDK%\bin\javac.exe" goto :nosdk
if not exist "%KEY%" (
  "%JDK%\bin\keytool.exe" -genkeypair -keystore "%KEY%" -storepass android -keypass android -alias androiddebugkey -dname "CN=Android Debug,O=Android,C=US" -keyalg RSA -keysize 2048 -validity 10000 >nul
)
set "PATH=%JDK%\bin;%PATH%"
set "JAVA_HOME=%JDK%"

if exist obj rmdir /s /q obj
mkdir obj\res obj\assets obj\classes
if not exist bin mkdir bin

rem Resources and pages, with the pictures and the font taken from the brand kit.
xcopy /e /q /y res obj\res\ >nul
xcopy /e /q /y assets obj\assets\ >nul
for %%D in (mipmap-mdpi mipmap-xhdpi mipmap-xxxhdpi drawable-nodpi) do mkdir obj\res\%%D
copy /y ..\brand\app-icon\sunyx-app-icon-48.png obj\res\mipmap-mdpi\ic_launcher.png >nul
copy /y ..\brand\app-icon\sunyx-app-icon-96.png obj\res\mipmap-xhdpi\ic_launcher.png >nul
copy /y ..\brand\app-icon\sunyx-app-icon-256.png obj\res\mipmap-xxxhdpi\ic_launcher.png >nul
copy /y ..\brand\mark\sunyx-mark-on-dark-512.png obj\res\drawable-nodpi\mark.png >nul
copy /y ..\brand\fonts\SpaceGrotesk-SemiBold.ttf obj\assets\font.ttf >nul
copy /y ..\renderer\logo.png obj\assets\logo.png >nul

rem The version code counts up with each build (minutes since 2026), so Android installs a newer build over an older one.
for /f %%N in ('powershell -NoProfile -Command "[int](([DateTime]::UtcNow - [DateTime]'2026-01-01').TotalMinutes)"') do set "VCODE=%%N"

"%BT%\aapt2.exe" compile --dir obj\res -o obj\res.zip
if errorlevel 1 goto :failed
"%BT%\aapt2.exe" link -o obj\app.apk -I "%JAR%" --manifest AndroidManifest.xml -A obj\assets obj\res.zip ^
  --min-sdk-version 30 --target-sdk-version 35 --version-code %VCODE% --version-name 1.0.0
if errorlevel 1 goto :failed

"%JDK%\bin\javac.exe" -nowarn --release 11 -encoding UTF-8 -cp "%JAR%" -d obj\classes src\app\sunyx\remote\*.java
if errorlevel 1 goto :failed
"%JDK%\bin\jar.exe" cf obj\classes.jar -C obj\classes .
call "%BT%\d8.bat" --release --min-api 30 --lib "%JAR%" --output obj obj\classes.jar
if errorlevel 1 goto :failed

pushd obj
"%BT%\aapt.exe" add app.apk classes.dex >nul
popd
if errorlevel 1 goto :failed
"%BT%\zipalign.exe" -f -p 4 obj\app.apk obj\aligned.apk
if errorlevel 1 goto :failed
call "%BT%\apksigner.bat" sign --ks "%KEY%" --ks-pass pass:android --key-pass pass:android --ks-key-alias androiddebugkey --out bin\SunyxRemote.apk obj\aligned.apk
if errorlevel 1 goto :failed
echo Built phone\bin\SunyxRemote.apk
exit /b 0

:nosdk
echo The Android SDK or a JDK was not found, so the phone app was not built.
if exist bin\SunyxRemote.apk echo The last built app, phone\bin\SunyxRemote.apk, is used instead.
exit /b 0

:failed
echo Building the phone app failed.
exit /b 1
