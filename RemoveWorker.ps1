# Windows locks the running uninstaller. Wait for that exact process before removing its temporary copy.
& {
    $ErrorActionPreference = 'Stop'
    $leaf = $env:SSM_WORKER_NAME
    if ($leaf -cnotmatch '^SuiShouMirror-Uninstall-[a-f0-9]{32}\.exe$') { exit 1 }
    $path = [IO.Path]::Combine([IO.Path]::GetTempPath(), $leaf)
    $worker = Get-Process -Id ([int]$env:SSM_WORKER_PID) -ErrorAction SilentlyContinue
    if ($worker) {
        if ($worker.Path -ne $path) { exit 1 }
        $worker.WaitForExit()
    }
    $file = Get-Item -LiteralPath $path
    if ($file.Attributes -band [IO.FileAttributes]::ReparsePoint) { exit 1 }
    $sha = [System.Security.Cryptography.SHA256]::Create()
    $stream = [IO.File]::OpenRead($path)
    try { $digest = [BitConverter]::ToString($sha.ComputeHash($stream)).Replace('-', '') }
    finally { $stream.Dispose(); $sha.Dispose() }
    if ($digest -ne $env:SSM_WORKER_HASH) { exit 1 }
    Remove-Item -LiteralPath $path -ErrorAction Stop
}
