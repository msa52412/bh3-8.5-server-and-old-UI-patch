' One-click CLIENT restart for BH3 8.5 private server.
'
' Why this file exists:
'   The full launcher starts the server and then BH3.exe in one go. When you
'   only want to restart the game (e.g. after changing bh3patch.ini), this
'   wrapper does just that: it reuses the already running server (or starts it
'   if gone), then relaunches BH3.exe with pre-injection of bh3rpc.dll.
'
' Connection mode is DIRECT (proxy_mode=off): hosts maps the game/SDK/asset
' domains to 127.0.0.1 and the client talks to KianaBH on 80/443 itself.
' No http_proxy env is set, no mitmproxy is involved.
'
' Layout it expects (root = this file's folder):
'   <root>\app\tools\python\python.exe
'   <root>\app\_launch\relaunch_client.py
Option Explicit

Dim fso, sh, here, py, script, cmd
Set fso = CreateObject("Scripting.FileSystemObject")
Set sh = CreateObject("Shell.Application")

here = fso.GetParentFolderName(WScript.ScriptFullName)
py = fso.BuildPath(here, "app\tools\python\python.exe")
script = fso.BuildPath(here, "app\_launch\relaunch_client.py")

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
    LogFail "bundled python missing: " & py
    WScript.Quit 1
End If

If Not fso.FileExists(script) Then
    LogFail "script missing: " & script
    WScript.Quit 1
End If

' chcp 65001 first: the script prints UTF-8 and the default console codepage
' (936) would turn Chinese into mojibake.
cmd = "/c chcp 65001>nul & """ & py & """ """ & script & """ & echo. & pause"

sh.ShellExecute "cmd.exe", cmd, here, "runas", 1
