# Fiesta Lab v0.6.1 - exact HTTP.sys name, loopback-only bounded service control.
$ErrorActionPreference = 'Stop'
$identity = [Security.Principal.WindowsIdentity]::GetCurrent()
$principal = New-Object Security.Principal.WindowsPrincipal($identity)
if ($principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    throw 'Lancer ce panneau dans PowerShell NORMAL, pas administrateur.'
}
$python = Join-Path $env:USERPROFILE 'anaconda3\python.exe'
$backend = Join-Path $PSScriptRoot 'control_center_v061.py'
if (!(Test-Path -LiteralPath $python) -or !(Test-Path -LiteralPath $backend)) {
    throw 'Python Anaconda ou control_center_v061.py introuvable.'
}
$hosts = Join-Path $env:SystemRoot 'System32\drivers\etc\hosts'
$mapped = @(Get-Content -LiteralPath $hosts | ForEach-Object {
    $parts = @(($_ -split '#',2)[0].Trim() -split '\s+')
    if ($parts.Count -gt 1 -and $parts[1..($parts.Count-1)] -contains 'fiestalab.lh') { $parts[0] }
})
if ($mapped.Count -eq 0 -or @($mapped | Where-Object { $_ -ne '127.0.0.2' }).Count -gt 0) {
    throw 'Verifier hosts : 127.0.0.2 fiestalab.lh (sans autre adresse pour ce nom).'
}
function IPv4Address($address) {
    if ($address.IsIPv4MappedToIPv6) { return $address.MapToIPv4() }
    return $address
}
Add-Type -AssemblyName System.Net.Http
$handler = New-Object System.Net.Http.HttpClientHandler
$handler.UseProxy = $false
$handler.UseCookies = $false
$handler.AllowAutoRedirect = $false
$client = New-Object System.Net.Http.HttpClient($handler)
$client.Timeout = [TimeSpan]::FromSeconds(40)
$listener = New-Object System.Net.HttpListener
$listener.Prefixes.Add('http://fiestalab.lh:80/')
$proc = $null
$probe = $null
$serviceNames = @('_Account','_AccountLog','_Login','_Character','_GameLog','_WorldManager','_GamigoZR','_Zone0','_Zone1','_Zone2','_Zone3','_Zone4')
$actionPaths = @(foreach ($action in @('start','stop','restart')) { foreach ($name in $serviceNames) { '/api/service/' + $action + '/' + $name } })
try {
    # Never stop or replace another process on the backend port.
    $probe = [System.Net.Sockets.TcpListener]::new([System.Net.IPAddress]::Parse('127.0.0.2'),18080)
    $probe.ExclusiveAddressUse = $true
    $probe.Start()
    $probe.Stop()
    $probe = $null
    $listener.Start()
    $proc = Start-Process -FilePath $python -ArgumentList @('-u', ('"{0}"' -f $backend)) -NoNewWindow -PassThru
    $ready = $false
    for ($i=0; $i -lt 30; $i++) {
        if ($proc.HasExited) { throw 'Le collecteur Python a quitte.' }
        try {
            $test = $client.GetAsync('http://127.0.0.2:18080/api/status').GetAwaiter().GetResult()
            try { $ready = $test.IsSuccessStatusCode } finally { $test.Dispose() }
        } catch { $ready = $false }
        if ($ready) { break }
        Start-Sleep -Milliseconds 200
    }
    if (!$ready -or $proc.HasExited) { throw 'Collecteur local non disponible.' }
    Write-Host 'Fiesta Lab v0.6.1 : http://fiestalab.lh - Ctrl+C pour quitter.'
    Start-Process 'http://fiestalab.lh'
    while ($listener.IsListening) {
        $ctx = $listener.GetContext()
        $req = $ctx.Request
        $res = $ctx.Response
        $upstream = $null
        $forward = $null
        try {
            $res.Headers['Cache-Control'] = 'no-store'
            $res.Headers['X-Content-Type-Options'] = 'nosniff'
            $res.Headers['X-Frame-Options'] = 'DENY'
            $res.Headers['Content-Security-Policy'] = "default-src 'none'; script-src 'unsafe-inline'; style-src 'unsafe-inline'; connect-src 'self'; frame-ancestors 'none'; base-uri 'none'"
            $local = IPv4Address $req.LocalEndPoint.Address
            $remote = IPv4Address $req.RemoteEndPoint.Address
            if ($local.ToString() -ne '127.0.0.2' -or ![System.Net.IPAddress]::IsLoopback($remote) -or $req.Headers['Host'] -notin @('fiestalab.lh','fiestalab.lh:80')) {
                $res.StatusCode = 403
            } elseif ($req.HasEntityBody -or $req.HttpMethod -notin @('GET','POST')) {
                $res.StatusCode = 405
            } elseif ($req.HttpMethod -eq 'GET' -and $req.RawUrl -cnotin @('/','/api/status','/api/export')) {
                $res.StatusCode = 404
            } elseif ($req.HttpMethod -eq 'POST' -and (($req.RawUrl -cnotin $actionPaths -and $req.RawUrl -cnotmatch '^/api/group/(start|stop|restart)/[01]{12} $req.Headers['Origin'] -cne 'http://fiestalab.lh' -or ([string]$req.Headers['X-Fiesta-Token']).Length -ne 43)) {
                $res.StatusCode = 403
            } elseif ($proc.HasExited) {
                $res.StatusCode = 502
            } else {
                if ($req.HttpMethod -eq 'POST') {
                    $forward = [System.Net.Http.HttpRequestMessage]::new([System.Net.Http.HttpMethod]::Post, ('http://127.0.0.2:18080' + $req.RawUrl))
                    $forward.Content = [System.Net.Http.ByteArrayContent]::new([byte[]]@())
                    [void]$forward.Headers.TryAddWithoutValidation('Origin','http://fiestalab.lh')
                    [void]$forward.Headers.TryAddWithoutValidation('X-Fiesta-Token',$req.Headers['X-Fiesta-Token'])
                    $upstream = $client.SendAsync($forward).GetAwaiter().GetResult()
                } else {
                $upstream = $client.GetAsync('http://127.0.0.2:18080' + $req.RawUrl).GetAwaiter().GetResult()
                }
                $res.StatusCode = [int]$upstream.StatusCode
                if ($upstream.Content.Headers.ContentType) { $res.ContentType = $upstream.Content.Headers.ContentType.ToString() }
                if ($req.RawUrl -eq '/api/export' -and $upstream.IsSuccessStatusCode) {
                    $res.Headers['Content-Disposition'] = 'attachment; filename="fiestalab-diagnostic.json"'
                }
                $bytes = $upstream.Content.ReadAsByteArrayAsync().GetAwaiter().GetResult()
                $res.ContentLength64 = $bytes.Length
                $res.OutputStream.Write($bytes,0,$bytes.Length)
            }
        } catch {
            try { $res.StatusCode = 502 } catch {}
        } finally {
            if ($upstream) { $upstream.Dispose() }
            if ($forward) { $forward.Dispose() }
            try { $res.Close() } catch {}
        }
    }
} finally {
    if ($probe) { $probe.Stop() }
    $listener.Close()
    $client.Dispose()
    if ($proc) {
        try { if (!$proc.HasExited) { $proc.Kill(); $proc.WaitForExit(3000) | Out-Null } } catch {}
        $proc.Dispose()
    }
}
) -or $req.Headers['Origin'] -cne 'http://fiestalab.lh' -or ([string]$req.Headers['X-Fiesta-Token']).Length -ne 43)) {
                $res.StatusCode = 403
            } elseif ($proc.HasExited) {
                $res.StatusCode = 502
            } else {
                if ($req.HttpMethod -eq 'POST') {
                    $forward = [System.Net.Http.HttpRequestMessage]::new([System.Net.Http.HttpMethod]::Post, ('http://127.0.0.2:18080' + $req.RawUrl))
                    $forward.Content = [System.Net.Http.ByteArrayContent]::new([byte[]]@())
                    [void]$forward.Headers.TryAddWithoutValidation('Origin','http://fiestalab.lh')
                    [void]$forward.Headers.TryAddWithoutValidation('X-Fiesta-Token',$req.Headers['X-Fiesta-Token'])
                    $upstream = $client.SendAsync($forward).GetAwaiter().GetResult()
                } else {
                $upstream = $client.GetAsync('http://127.0.0.2:18080' + $req.RawUrl).GetAwaiter().GetResult()
                }
                $res.StatusCode = [int]$upstream.StatusCode
                if ($upstream.Content.Headers.ContentType) { $res.ContentType = $upstream.Content.Headers.ContentType.ToString() }
                if ($req.RawUrl -eq '/api/export' -and $upstream.IsSuccessStatusCode) {
                    $res.Headers['Content-Disposition'] = 'attachment; filename="fiestalab-diagnostic.json"'
                }
                $bytes = $upstream.Content.ReadAsByteArrayAsync().GetAwaiter().GetResult()
                $res.ContentLength64 = $bytes.Length
                $res.OutputStream.Write($bytes,0,$bytes.Length)
            }
        } catch {
            try { $res.StatusCode = 502 } catch {}
        } finally {
            if ($upstream) { $upstream.Dispose() }
            if ($forward) { $forward.Dispose() }
            try { $res.Close() } catch {}
        }
    }
} finally {
    if ($probe) { $probe.Stop() }
    $listener.Close()
    $client.Dispose()
    if ($proc) {
        try { if (!$proc.HasExited) { $proc.Kill(); $proc.WaitForExit(3000) | Out-Null } } catch {}
        $proc.Dispose()
    }
}
