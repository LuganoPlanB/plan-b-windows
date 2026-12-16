$state = Get-Content -LiteralPath $env:CAIRO_GUEST_FIXTURE -Raw | ConvertFrom-Json
Add-Content -LiteralPath $state.trace -Value ($args -join ' ')
switch ($args[0]) {
    'list' { if ($state.registered) { '"Cairo-Fixture" {00000000-0000-0000-0000-000000000000}' }; exit 0 }
    'showvminfo' {
        'CfgFile="' + $state.config + '"'
        'nic1="' + $state.nic + '"'
        'clipboard="' + $state.clipboard + '"'
        'clipboard_file_transfers="' + $state.transfers + '"'
        'draganddrop="' + $state.drag + '"'
        $state.extra
        exit 0
    }
    'startvm' { if (($args -join ' ') -ne 'startvm Cairo-Fixture --type headless') { throw 'Unexpected start invocation' }; exit 0 }
    default { throw 'Unexpected mutation in fixture.' }
}
