$ErrorActionPreference = 'Stop'
Set-Location -LiteralPath (Split-Path -Parent $PSScriptRoot)
$port = 12447
if ([Net.NetworkInformation.IPGlobalProperties]::GetIPGlobalProperties().GetActiveUdpListeners().Port -contains $port) {
    throw "Local UDP port $port is already in use."
}
$data = Join-Path $env:TEMP ('ReclamationHunt-' + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $data | Out-Null
$config = Join-Path $data 'server.toml'
New-Item -ItemType File -Path $config | Out-Null
$settings = @(
    'net.bindto=127.0.0.1', "net.port=$port", 'status.enabled=false', 'hub.advertise=false',
    'auth.allowlocal=true', 'console.loginlocal=true', 'game.map=WastelandHuntTest',
    'game.map_rotation=false', 'game.usepersistence=false', 'game.lobbyenabled=true',
    'game.lobbyduration=60', 'game.defaultpreset=Sandbox'
)
$serverArgs = @('--data-dir', ('"' + $data + '"'), '--config-file', ('"' + $config + '"'))
foreach ($setting in $settings) { $serverArgs += @('--cvar', $setting) }
Write-Host "Test data: $data"
Write-Host 'Ready up as Wastelander. Use startround in the server console to skip the countdown.'
$server = Start-Process -FilePath '.\bin\Content.Server\Content.Server.exe' -ArgumentList $serverArgs -PassThru -NoNewWindow
$client = $null
try {
    $deadline = (Get-Date).AddMinutes(5)
    do {
        Start-Sleep -Milliseconds 750
        if ($server.HasExited) { throw 'Server exited during startup.' }
        if ((Get-Date) -gt $deadline) { throw 'Timed out waiting for the local server.' }
    } until ([Net.NetworkInformation.IPGlobalProperties]::GetIPGlobalProperties().GetActiveUdpListeners().Port -contains $port)
    $client = Start-Process -FilePath '.\bin\Content.Client\Content.Client.exe' -ArgumentList "--connect --connect-address udp://127.0.0.1:$port --username LocalHunter" -PassThru
    while (!$client.HasExited -and !$server.HasExited) { Start-Sleep -Seconds 1 }
    if ($server.HasExited -and $server.ExitCode -ne 0) { throw 'Server exited with an error.' }
    if ($client.HasExited -and $client.ExitCode -ne 0) { throw 'Client exited with an error.' }
} finally {
    foreach ($process in @($client, $server)) {
        if ($null -ne $process -and !$process.HasExited) { Stop-Process -InputObject $process }
    }
}
