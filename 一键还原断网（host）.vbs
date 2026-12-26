' One-click restore network (hosts) for BH3 8.5 private server.
'
' What it does:
'   Removes the managed "# >>> BH3 local server ... <<<" block from
'   C:\Windows\System32\drivers\etc\hosts, flushes DNS, and turns off a dead
'   system proxy if one is left pointing at a non-running local port.
'   The 9.2 hosts block (if present) is left untouched.
'
' Why elevated: the hosts file can only be written as administrator.
' The work is done by app\_launch\launch_all.py restore-hosts, using the
' bundled interpreter app\tools\python\python.exe (same as the other .vbs).
Option Explicit

Dim fso, sh, here, py, script, cmd
Set fso = CreateObject("Scripting.FileSystemObject")
Set sh = CreateObject("Shell.Application")

here = fso.GetParentFolderName(WScript.ScriptFullName)
py = fso.BuildPath(here, "app\tools\python\python.exe")
script = fso.BuildPath(here, "app\_launch\launch_all.py")

Sub LogFail(msg)
    Dim ts, dir, path, stream
    On Error Resume Next
    ts = Now
    dir = fso.BuildPath(here, "logs")
    If Not fso.FolderExists(dir) Then fso.CreateFolder dir
    path = fso.BuildPath(dir, "launcher_" & Year(ts) & _
           Right("0" & Month(ts), 2) & Right("0" & Day(ts), 2) & ".log")
    Set stream = fso.OpenTextFile(path, 8, True)
    stream.WriteLine "[" & ts & "] [vbs-restore-host] " & msg
    stream.Close
End Sub

If Not fso.FileExists(py) Then
    LogFail "bundled python missing: " & py
    WScript.Quit 1
End If

If Not fso.FileExists(script) Then
    LogFail "launcher script missing: " & script
    WScript.Quit 1
End If

cmd = "/c chcp 65001>nul & """ & py & """ """ & script & """ restore-hosts & echo. & pause"
sh.ShellExecute "cmd.exe", cmd, here, "runas", 1
