# Builds dist\MicPause.exe with the C# compiler that ships with Windows.
$fw = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
$md = "$env:WINDIR\System32\WinMetadata"
New-Item -ItemType Directory -Force "$PSScriptRoot\dist" | Out-Null
& "$fw\csc.exe" /nologo /target:winexe /optimize+ /out:"$PSScriptRoot\dist\MicPause.exe" `
    /win32icon:"$PSScriptRoot\icon.ico" `
    /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:"$fw\System.Runtime.dll" `
    /r:"$md\Windows.Foundation.winmd" /r:"$md\Windows.Media.winmd" `
    "$PSScriptRoot\MicPause.cs" "$PSScriptRoot\Dashboard.cs"
