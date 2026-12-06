# Fiesta Lab - scoped service operator access, Windows PowerShell 5.1.
# Audit by default. No executable is launched; no service configuration is changed.
[CmdletBinding()]
param(
    [ValidateSet('Audit','Apply','Restore')][string]$Mode = 'Audit',
    [string]$Account,
    [string[]]$VerifiedServices,
    [string]$Backup
)
$ErrorActionPreference = 'Stop'
$names = @('_Account','_AccountLog','_Login','_Character','_GameLog','_WorldManager','_GamigoZR','_Zone0','_Zone1','_Zone2','_Zone3','_Zone4')
$sc = Join-Path $env:SystemRoot 'System32\sc.exe'
$section = [System.Security.AccessControl.AccessControlSections]::Access
$identity = [Security.Principal.WindowsIdentity]::GetCurrent()
$principal = [Security.Principal.WindowsPrincipal]::new($identity)

function Get-Descriptor([string]$Name) {
    $out = @(& $sc sdshow $Name)
    if ($LASTEXITCODE -ne 0) { throw "Cannot read service ACL: $Name" }
    $line = @($out | ForEach-Object { "$_".Trim() } | Where-Object { $_ -match '^(D:|O:|G:|S:)' })
    if ($line.Count -ne 1) { throw "Unexpected SDDL output: $Name" }
    $sd = [System.Security.AccessControl.RawSecurityDescriptor]::new([string]$line[0])
    if ($null -eq $sd.DiscretionaryAcl) { throw "No explicit DACL: $Name" }
    return $sd
}
function Get-Dacl([string]$Name) {
    return (Get-Descriptor $Name).GetSddlForm($section)
}
function Set-Dacl([string]$Name,[string]$Dacl) {
    if ($Name -cnotin $names -or !$Dacl.StartsWith('D:')) { throw 'Invalid service or DACL.' }
    $null = [System.Security.AccessControl.RawSecurityDescriptor]::new($Dacl)
    $out = @(& $sc sdset $Name $Dacl)
    if ($LASTEXITCODE -ne 0) { throw "ACL write failed: $Name : $out" }
    if ((Get-Dacl $Name) -cne $Dacl) { throw "ACL verification failed: $Name" }
}

if ($Mode -eq 'Audit') {
    foreach ($n in $names) {
        try {
            $s = Get-CimInstance Win32_Service -Filter "Name='$n'"
            if (!$s) { throw 'Service absent' }
            [pscustomobject]@{Service=$n;State=$s.State;Mode=$s.StartMode;Identity=$s.StartName;Path=$s.PathName;DACL=(Get-Dacl $n)}
        } catch { [pscustomobject]@{Service=$n;Error=$_.Exception.Message} }
    }
    return
}
if (!$principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    throw 'Apply and Restore require an administrator PowerShell.'
}
if ($Mode -eq 'Apply') {
    if (!$Account -or !$VerifiedServices) {
        throw 'Specify the exact operator account and explicitly reviewed service names.'
    }
    if ($Account -notmatch '^[^\\]+\\[^\\]+$') { throw 'Specify DOMAIN\User from whoami in the normal session.' }
    $sid = ([System.Security.Principal.NTAccount]::new($Account)).Translate([System.Security.Principal.SecurityIdentifier])
    if (!$sid.IsAccountSid()) { throw 'An individual account SID is required.' }
    # This setup only delegates to the current elevated user's own identity.
    if ($sid.Value -ne $identity.User.Value) { throw 'Elevate the same Windows account used by Control Center.' }
    $chosen = @($VerifiedServices | Select-Object -Unique)
    foreach ($n in $chosen) {
        if ($n -cnotin $names) { throw "Unknown service: $n" }
        if ($n -eq '_AccountLog') { throw 'AccountLog is not in this reviewed-service delegation batch; its prior detection remains unresolved.' }
    }
    $entries = @(foreach ($n in $chosen) {
        $sd = Get-Descriptor $n
        $original = $sd.GetSddlForm($section)
        # Preserve every existing ACE. Only append START (0x10) and STOP (0x20).
        # Do not rewrite unusual/inherited ACLs automatically.
        $common = [System.Security.AccessControl.CommonSecurityDescriptor]::new($false,$false,$original)
        if (!$common.IsDiscretionaryAclCanonical) { throw "Noncanonical DACL: $n" }
        if (@($sd.DiscretionaryAcl | Where-Object { $_.IsInherited }).Count) { throw "Inherited ACE present: $n" }
        $allowed = 0
        foreach ($ace in $sd.DiscretionaryAcl) {
            if ($ace -is [System.Security.AccessControl.CommonAce] -and $ace.SecurityIdentifier.Value -eq $sid.Value -and $ace.AceQualifier -eq [System.Security.AccessControl.AceQualifier]::AccessAllowed) {
                $allowed = $allowed -bor $ace.AccessMask
            }
        }
        if (($allowed -band 0x30) -ne 0x30) {
            $newAce = [System.Security.AccessControl.CommonAce]::new(
                [System.Security.AccessControl.AceFlags]::None,
                [System.Security.AccessControl.AceQualifier]::AccessAllowed,
                0x30,$sid,$false,$null)
            $sd.DiscretionaryAcl.InsertAce($sd.DiscretionaryAcl.Count,$newAce)
        }
        [pscustomobject]@{Name=$n;Before=$original;After=$sd.GetSddlForm($section)}
    })
    $entries | Format-Table Name,Before,After -Wrap | Out-Host
    Write-Host "Operator: $Account ($sid)"
    if ((Read-Host 'Type APPLY to confirm START/STOP rights for these reviewed services') -cne 'APPLY') { return }
    # Create a unique backup, never overwrite a previous backup.
    $backupPath = Join-Path $env:USERPROFILE ('FiestaLab-SCM-' + [guid]::NewGuid().ToString('N') + '.json')
    $record = [pscustomobject]@{Version=1;Computer=$env:COMPUTERNAME;Account=$Account;SID=$sid.Value;Created=(Get-Date).ToString('o');Entries=$entries}
    $record | ConvertTo-Json -Depth 6 | Set-Content -LiteralPath $backupPath -Encoding UTF8
    Write-Host "Backup: $backupPath"
    $attempted = [System.Collections.Generic.List[object]]::new()
    try {
        foreach ($e in $entries) {
            if ((Get-Dacl $e.Name) -cne $e.Before) { throw "ACL changed concurrently: $($e.Name)" }
            if ($e.Before -ceq $e.After) { Write-Host "$($e.Name): already configured"; continue }
            $attempted.Add($e)
            Set-Dacl $e.Name $e.After
            Write-Host "$($e.Name): rights configured"
        }
    } catch {
        $failure = $_
        foreach ($e in $attempted) {
            try {
                if ((Get-Dacl $e.Name) -ceq $e.After) { Set-Dacl $e.Name $e.Before }
                elseif ((Get-Dacl $e.Name) -cne $e.Before) { Write-Warning "Inspect changed ACL manually: $($e.Name)" }
            } catch { Write-Warning "Rollback failed for $($e.Name): $_" }
        }
        throw $failure
    }
    Write-Host 'No services were started. Reopen Control Center normally.'
    return
}

if (!$Backup) { throw 'Specify the original backup JSON path.' }
$r = Get-Content -LiteralPath $Backup -Raw | ConvertFrom-Json
if ($r.Version -ne 1 -or $r.Computer -ne $env:COMPUTERNAME -or $r.SID -ne $identity.User.Value) { throw 'Backup does not match this computer and user.' }
$restore = @($r.Entries)
foreach ($e in $restore) {
    if ($e.Name -cnotin $names -or $e.Name -eq '_AccountLog') { throw 'Backup contains an unexpected service.' }
    $before = [System.Security.AccessControl.RawSecurityDescriptor]::new([string]$e.Before)
    $after = [System.Security.AccessControl.RawSecurityDescriptor]::new([string]$e.After)
    $current = Get-Dacl $e.Name
    if ($current -cne $e.Before -and $current -cne $e.After) { throw "ACL changed since backup: $($e.Name)" }
}
$restore | Format-Table Name,Before,After -Wrap | Out-Host
if ((Read-Host 'Type RESTORE to restore the original permissions') -cne 'RESTORE') { return }
foreach ($e in $restore) {
    if ((Get-Dacl $e.Name) -ceq $e.Before) { continue }
    if ((Get-Dacl $e.Name) -cne $e.After) { throw "ACL changed concurrently: $($e.Name)" }
    Set-Dacl $e.Name $e.Before
    Write-Host "$($e.Name): restored"
}
