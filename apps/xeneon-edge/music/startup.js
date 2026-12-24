// Windows Script Host. Enable/Disable own only this user's Edge Music shortcut.
// Keep the resolved Node path so logon does not depend on a terminal's PATH.
/* global WScript, ActiveXObject, GetObject */
(function () {
  var args = WScript.Arguments;
  var fso = new ActiveXObject('Scripting.FileSystemObject');
  var shell = new ActiveXObject('WScript.Shell');
  var script = WScript.ScriptFullName;
  var folder = fso.GetParentFolderName(script);
  var helper = fso.BuildPath(folder, 'bridge.mjs');
  var mode = args.length ? args.Item(0) : '';
  var node = args.length > 1 ? args.Item(1) : '';
  var startup = args.length > 2 ? args.Item(2) : shell.SpecialFolders('Startup');
  var linkPath = fso.BuildPath(startup, 'ProPig Edge Music.lnk');
  var prefix = '"' + script + '" Start ';
  var legacy = '-WindowStyle Hidden -NoProfile -NonInteractive -File "' +
    fso.BuildPath(folder, 'startup.ps1') + '" -Action Start';
  var host = fso.BuildPath(fso.GetParentFolderName(WScript.FullName), 'wscript.exe');
  function fail(message) {
    if (mode !== 'Start') WScript.Echo(message);
    WScript.Quit(1);
  }
  if (mode !== 'Start' && mode !== 'Enable' && mode !== 'Disable') fail('Unknown action.');
  if (mode !== 'Start' && fso.FileExists(linkPath)) {
    var old = shell.CreateShortcut(linkPath);
    if (old.Arguments !== legacy &&
        (old.TargetPath.toLowerCase() !== host.toLowerCase() || old.Arguments.indexOf(prefix) !== 0)) {
      fail('A different Edge Music installation owns this shortcut. Disable that copy first.');
    }
  }
  if (mode === 'Disable') {
    if (fso.FileExists(linkPath)) fso.DeleteFile(linkPath);
    WScript.Echo('Automatic startup disabled. Sign out to stop the current helper.');
    return;
  }
  if (!node || !fso.FileExists(node) || fso.GetFileName(node).toLowerCase() !== 'node.exe' ||
      !(parseInt(fso.GetFileVersion(node), 10) >= 22)) fail('Use Node.js 22 or newer.');
  if (!fso.FileExists(helper) || !fso.FileExists(fso.BuildPath(folder, 'pair.json'))) fail('Missing helper or pairing.');
  function running() {
    var processes = GetObject('winmgmts:root\\cimv2').ExecQuery("SELECT CommandLine FROM Win32_Process WHERE Name='node.exe'");
    /* global Enumerator */
    for (var it = new Enumerator(processes); !it.atEnd(); it.moveNext()) {
      if (String(it.item().CommandLine).indexOf('"' + helper + '"') !== -1) return true;
    }
    return false;
  }
  if (!running()) {
    shell.CurrentDirectory = folder;
    shell.Run('"' + node + '" "' + helper + '"', 0, false);
    WScript.Sleep(900);
    if (!running()) fail('Could not start Edge Music. Check port 17832 or run Start.cmd for details.');
  }
  if (mode === 'Enable') {
    var link = shell.CreateShortcut(linkPath);
    link.TargetPath = host;
    link.Arguments = prefix + '"' + node + '"';
    link.WorkingDirectory = folder;
    link.Description = 'Edge Music - XENEON EDGE';
    link.Save();
    WScript.Echo('Edge Music is running. Automatic startup enabled for this Windows user.');
  }
}());
