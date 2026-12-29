$script:serviceName = 'MongoDB'
$script:successExitCode = 0
$script:failureExitCode = 1
$script:reachWaitSeconds = 60
$script:connectAttemptMilliseconds = 5000
$script:retryPauseSeconds = 5
$script:serviceStoppedFormat = 'the MongoDB service is not running ({0}); start it, or set MongoServerHost and MongoServerPort to name another test server'
$script:serviceRunningMessage = 'the MongoDB service is running'
$script:hostWithoutPortMessage = 'MongoServerHost is set in the environment without MongoServerPort'
$script:endpointFormat = '{0}:{1}'
$script:unreachableFormat = 'nothing accepted a connection on {0} (MongoServerHost from the environment) within {1} seconds'
$script:reachableFormat = 'MongoServerHost taken from the environment, and {0} accepts connections'

if ([string]::IsNullOrWhiteSpace($env:MongoServerHost)) {
    $mongo = Get-Service -Name $script:serviceName -ErrorAction SilentlyContinue
    if (-not $mongo -or $mongo.Status -ne [ServiceProcess.ServiceControllerStatus]::Running) {
        Write-Host ($script:serviceStoppedFormat -f $mongo.Status)
        exit $script:failureExitCode
    }
    Write-Host $script:serviceRunningMessage
    exit $script:successExitCode
}
if ([string]::IsNullOrWhiteSpace($env:MongoServerPort)) {
    Write-Host $script:hostWithoutPortMessage
    exit $script:failureExitCode
}
$endpoint = $script:endpointFormat -f $env:MongoServerHost, $env:MongoServerPort
$reachable = $false
$deadline = [DateTimeOffset]::UtcNow.AddSeconds($script:reachWaitSeconds)
while (-not $reachable -and [DateTimeOffset]::UtcNow -lt $deadline) {
    $client = [Net.Sockets.TcpClient]::new()
    try { $reachable = $client.ConnectAsync($env:MongoServerHost, [int]$env:MongoServerPort).Wait($script:connectAttemptMilliseconds) -and $client.Connected }
    catch { $reachable = $false }
    finally { $client.Dispose() }
    if (-not $reachable) { Start-Sleep -Seconds $script:retryPauseSeconds }
}
if (-not $reachable) {
    Write-Host ($script:unreachableFormat -f $endpoint, $script:reachWaitSeconds)
    exit $script:failureExitCode
}
Write-Host ($script:reachableFormat -f $endpoint)
exit $script:successExitCode
