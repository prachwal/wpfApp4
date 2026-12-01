param(
    [Parameter(Mandatory)] [string] $Ip65,
    [Parameter(Mandatory)] [string] $Cc65,
    [Parameter(Mandatory)] [string] $OutputDirectory
)
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
$objects = @()
$files = @('drivers/rr-net', 'drivers/cs8900adriver', 'drivers/ethernet', 'drivers/c64timer',
    'ip65/ip65', 'ip65/config', 'ip65/arp', 'ip65/ip', 'ip65/icmp', 'ip65/udp',
    'ip65/eth', 'ip65/eth_buffer', 'ip65/arithmetic', 'ip65/copymem', 'ip65/timer')
$null = New-Item -ItemType Directory -Force -Path $OutputDirectory
foreach ($file in $files) {
    $source = Join-Path $Ip65 ($file + '.s')
    $object = Join-Path $OutputDirectory ((Split-Path -Leaf $file) + '.o')
    & (Join-Path $Cc65 'bin/ca65.exe') -I (Join-Path $Cc65 'asminc') -o $object $source
    $objects += $object
}
$probe = Join-Path $OutputDirectory 'udp-probe.o'
& (Join-Path $Cc65 'bin/ca65.exe') -o $probe (Join-Path $PSScriptRoot 'udp-probe.s')
& (Join-Path $Cc65 'bin/ld65.exe') -C (Join-Path $PSScriptRoot 'udp-probe.cfg') -o (Join-Path $OutputDirectory 'udp-probe.bin') $probe @objects
