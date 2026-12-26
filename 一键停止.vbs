' One-click stop for BH3 8.5 private server.
'
' Same reasoning as the start .vbs: BH3.exe runs elevated, so a non-elevated
' taskkill cannot close it. This file elevates, then the Python launcher stops
' the server (HTTP 80 + HTTPS 443 + KCP 21000) and any leftover helper.
'
' Connection mode is DIRECT (proxy_mode=off): there is no mitmproxy to stop.
'
' Layout it expects (the root is this file's folder):
'   <root>\app\tools\python\python.exe     bundled interpreter
'   <root>\app\_launch\launch_all.py       real launcher
Option Explicit

Dim fso, sh, here, py, script, cmd
Set fso = CreateObject("Scripting.FileSystemObject")
Set sh = CreateObject("Shell.Application")

here = fso.GetParentFolderName(WScript.ScriptFullName)
py = fso.BuildPath(here, "app\tools\python\python.exe")
script = fso.BuildPath(here, "app\_launch\launch_all.py")

' No message box (no icon / no caption): failures go to the launcher's log.
Sub LogFail(msg)
    Dim ts, dir, path, stream
    On Error Resume Next
    ts = Now
    dir = fso.BuildPath(here, "logs")
    If Not fso.FolderExists(dir) Then fso.CreateFolder dir
    path = fso.BuildPath(dir, "launcher_" & Year(ts) & _
           Right("0" & Month(ts), 2) & Right("0" & Day(ts), 2) & ".log")
    Set stream = fso.OpenTextFile(path, 8, True)
    stream.WriteLine "[" & ts & "] [vbs] " & msg
    stream.Close
End Sub

If Not fso.FileExists(py) Then
    LogFail "bundled python missing: " & py & "  (repair: python app\_launch\bootstrap_python.py --force)"
    WScript.Quit 1
End If

If Not fso.FileExists(script) Then
    LogFail "launcher script missing: " & script
    WScript.Quit 1
End If

cmd = "/c chcp 65001>nul & """ & py & """ """ & script & """ stop & echo. & pause"

sh.ShellExecute "cmd.exe", cmd, here, "runas", 1
