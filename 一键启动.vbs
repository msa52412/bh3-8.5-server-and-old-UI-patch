' One-click start for BH3 8.5 private server.
'
' Why a VBS in front of the real script:
'   BH3.exe carries requireAdministrator in its manifest, and stopping it needs
'   the same elevation ("access denied" otherwise). A script cannot elevate
'   itself -- ShellExecute with the "runas" verb is the only reliable way, and
'   that call must come from an outer shell. So this file elevates, then the
'   Python launcher does the actual work.
'
' Connection mode: DIRECT (no mitmproxy).
'   app\_launch\config.json sets proxy_mode=off. hosts maps the game/SDK/asset
'   domains to 127.0.0.1, and KianaBH listens on BOTH 80 (HTTP) and 443 (HTTPS,
'   self-signed cert; the 8.5 client does not verify the chain). The client
'   connects straight to the local server.
'
' Layout it expects (the root is this file's folder):
'   <root>\app\tools\python\python.exe     bundled interpreter
'   <root>\app\_launch\launch_all.py       real launcher
'
' If the interpreter is missing, repair it with:
'   python app\_launch\bootstrap_python.py --force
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

' chcp 65001 first: the launcher prints UTF-8 and the default console codepage
' (936) would turn Chinese into mojibake.
cmd = "/c chcp 65001>nul & """ & py & """ """ & script & """ start & echo. & pause"

sh.ShellExecute "cmd.exe", cmd, here, "runas", 1
