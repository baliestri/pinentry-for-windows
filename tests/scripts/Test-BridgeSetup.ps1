<#
Checks no-argument bridge bootstrap from a streamed script using a disposable
gpgconf. Missing pinentry must be reported before broker or registry changes.
Then pairs a disposable client certificate with a built pfw.exe in a disposable
broker directory, lists it and removes it. The default executable is the newest
Release or Debug build under src/PinentryForWindows.Windows/bin; pass
-PfwExecutable to use another one. No autostart or registry entry is written.
#>

[Diagnostics.CodeAnalysis.SuppressMessageAttribute('PSAvoidUsingInvokeExpression', '',
  Justification = 'Reproduces the documented "irm ... | iex" bootstrap of tools/setup-bridge.ps1 with the repository copy.')]
[Diagnostics.CodeAnalysis.SuppressMessageAttribute('PSAvoidUsingWriteHost', '',
  Justification = 'The PASS lines are status messages for the person running the test, not pipeline data.')]
param(
  [string]$PfwExecutable
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$repo = (Resolve-Path (Join-Path -Path $PSScriptRoot -ChildPath '..' -AdditionalChildPath '..')).Path
$root = Join-Path -Path $repo -ChildPath 'artifacts' -AdditionalChildPath ('bridge-setup-test-' + [Guid]::NewGuid().ToString('N'))
$tools = Join-Path $root 'fake-bin'
$bindir = Join-Path $root 'gnupg-bin'
$broker = Join-Path $root 'broker'
$oldPath = $env:PATH
$oldLocalAppData = $env:LOCALAPPDATA
$oldBindir = $env:PFW_TEST_BINDIR

try {
  New-Item -ItemType Directory -Path $tools, $bindir -Force | Out-Null
  [System.IO.File]::WriteAllLines((Join-Path $tools 'gpgconf.cmd'), @(
      '@echo off'
      'if "%1" == "--list-dirs" if "%2" == "bindir" ('
      '  echo %PFW_TEST_BINDIR%'
      '  exit /b 0'
      ')'
      'exit /b 2'
    ))

  $env:PATH = "$tools;$oldPath"
  $env:LOCALAPPDATA = $root
  $env:PFW_TEST_BINDIR = $bindir -replace '^([A-Za-z]):', '$1%3a'
  $architecture = [System.Runtime.InteropServices.RuntimeInformation]::OSArchitecture.ToString()
  $asset = switch ($architecture) {
    'X64' {
      'pfw-windows-x86_64.exe'
    }
    'Arm64' {
      'pfw-windows-aarch64.exe'
    }
    default {
      throw "Unexpected test architecture: $architecture"
    }
  }
  $expected = Join-Path $bindir $asset
  $source = [System.IO.File]::ReadAllText((Join-Path $repo 'tools/setup-bridge.ps1'))

  $failure = $null
  try {
    $source | Invoke-Expression
  }
  catch {
    $failure = $_.Exception.Message
  }
  if ($failure -ne "Pinentry executable not found: $expected") {
    throw "Bridge did not reject the missing decoded path: $failure"
  }

  $env:PFW_TEST_BINDIR = 'relative-gnupg-bin'
  $failure = $null
  try {
    $source | Invoke-Expression
  }
  catch {
    $failure = $_.Exception.Message
  }
  if ($failure -notlike 'gpgconf returned an invalid bindir*') {
    throw "Bridge accepted a relative gpgconf path: $failure"
  }

  $custom = Join-Path $root 'custom\pfw-windows-x86_64.exe'
  $failure = $null
  try {
    & ([scriptblock]::Create($source)) -ExecutablePath $custom -Distribution archlinux `
      -RelayCertificatePath (Join-Path $root 'client.cer') -NoAutostart
  }
  catch {
    $failure = $_.Exception.Message
  }
  if ($failure -ne "Pinentry executable not found: $custom") {
    throw "Explicit executable path did not bypass gpgconf discovery: $failure"
  }

  if (Test-Path -LiteralPath $broker) {
    throw 'Bridge created broker material before validating the executable.'
  }
  Write-Host 'Streamed bridge bootstrap decoded gpgconf bindir and failed closed: PASS'

  if ([string]::IsNullOrWhiteSpace($PfwExecutable)) {
    $PfwExecutable = @('Release', 'Debug') |
      ForEach-Object {
        Join-Path -Path $repo -ChildPath 'src/PinentryForWindows.Windows/bin' `
          -AdditionalChildPath $_, 'net10.0-windows10.0.26100.0/pfw.exe'
      } |
      Where-Object { Test-Path -LiteralPath $_ -PathType Leaf } |
      Sort-Object { (Get-Item -LiteralPath $_).LastWriteTimeUtc } -Descending |
      Select-Object -First 1
    if (-not $PfwExecutable) {
      throw 'No built pfw.exe was found; build the solution or pass -PfwExecutable.'
    }
  }
  $PfwExecutable = [System.IO.Path]::GetFullPath($PfwExecutable)

  $key = [System.Security.Cryptography.ECDsa]::Create([System.Security.Cryptography.ECCurve+NamedCurves]::nistP256)
  try {
    $request = [System.Security.Cryptography.X509Certificates.CertificateRequest]::new(
      'CN=pfw-bridge-test', $key, [System.Security.Cryptography.HashAlgorithmName]::SHA256)
    $certificate = $request.CreateSelfSigned([DateTimeOffset]::UtcNow.AddMinutes(-1), [DateTimeOffset]::UtcNow.AddDays(1))
    try {
      $clientCertificate = Join-Path $root 'client.cer'
      [System.IO.File]::WriteAllBytes($clientCertificate,
        $certificate.Export([System.Security.Cryptography.X509Certificates.X509ContentType]::Cert))
    }
    finally {
      $certificate.Dispose()
    }
  }
  finally {
    $key.Dispose()
  }

  & ([scriptblock]::Create($source)) -ExecutablePath $PfwExecutable -BrokerDirectory $broker `
    -Distribution pfw-bridge-test -RelayCertificatePath $clientCertificate -NoAutostart | Out-Null

  $listed = @(& $PfwExecutable client list --broker-dir $broker)
  if ($LASTEXITCODE -ne 0 -or @($listed | Where-Object { $_ -like 'wsl:pfw-bridge-test  *' }).Count -ne 1) {
    throw "client list did not show the disposable pairing: $( $listed -join ' | ' )"
  }

  $removed = @(& $PfwExecutable client remove wsl:pfw-bridge-test --yes --broker-dir $broker)
  if ($LASTEXITCODE -ne 0) {
    throw "client remove failed: $( $removed -join ' | ' )"
  }

  $listed = @(& $PfwExecutable client list --broker-dir $broker)
  if ($LASTEXITCODE -ne 0 -or ($listed -join "`n") -ne 'No paired clients.') {
    throw "client remove left the pairing in place: $( $listed -join ' | ' )"
  }
  Write-Host 'Bridge pairing listed and removed with pfw client list/remove: PASS'
}
finally {
  $env:PATH = $oldPath
  $env:LOCALAPPDATA = $oldLocalAppData
  $env:PFW_TEST_BINDIR = $oldBindir
  if (Test-Path -LiteralPath $root) {
    Remove-Item -LiteralPath $root -Recurse -Force
  }
}
