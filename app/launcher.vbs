' Hidden launcher: wscript launcher.vbs <rotator|toggle|boot|panel|hotkeys>
Dim sh, fso, dir, mode
Set sh = CreateObject("WScript.Shell")
Set fso = CreateObject("Scripting.FileSystemObject")
dir = fso.GetParentFolderName(WScript.ScriptFullName)
mode = "boot"
If WScript.Arguments.Count > 0 Then mode = LCase(WScript.Arguments(0))
If mode <> "rotator" And mode <> "toggle" And mode <> "boot" And mode <> "panel" And mode <> "hotkeys" Then mode = "boot"
sh.Run "powershell.exe -NoProfile -NoLogo -ExecutionPolicy Bypass -WindowStyle Hidden -File """ & dir & "\" & mode & ".ps1""", 0, False
