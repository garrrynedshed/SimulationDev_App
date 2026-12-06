# Run after a Debug build.
$ErrorActionPreference = 'Stop'
$app = Join-Path $PSScriptRoot 'bin/Debug/net11.0/LegacyImport.dll'
$dir = Join-Path $PSScriptRoot ([IO.Path]::GetRandomFileName())
$null = New-Item -ItemType Directory -Path $dir
$utf8 = New-Object Text.UTF8Encoding($false)
function Check-Conversion($source, $expected, $sheet) {
    $before = (Get-FileHash $source).Hash
    $output = "$source.normalized.csv"
    $arguments = @($source, $output)
    if ($sheet) { $arguments += $sheet }
    & dotnet $app @arguments
    if ($LASTEXITCODE -ne 0 -or [IO.File]::ReadAllText($output) -cne $expected) {
        throw "Unexpected conversion for $source"
    }
    if ((Get-FileHash $source).Hash -ne $before) { throw "Source changed" }
    & dotnet $app @arguments
    if ($LASTEXITCODE -eq 0 -or [IO.File]::ReadAllText($output) -cne $expected) {
        throw "Output overwrite check failed"
    }
}
try {
    $csv = Join-Path $dir 'quoted.csv'
    [IO.File]::WriteAllText($csv, " A ,a,`n001,`"second,`"`"line`"`"`nend`",", $utf8)
    Check-Conversion $csv ("`"A`",`"a_2`",`"Column_3`"`r`n" +
        "`"001`",`"second,`"`"line`"`"`nend`",`"`"`r`n")
    $tsv = Join-Path $dir 'tab.tsv'
    [IO.File]::WriteAllText($tsv, "ID`tNote`r`n001`r`n002`t a `r`n", $utf8)
    Check-Conversion $tsv "`"ID`",`"Note`"`r`n`"001`",`"`"`r`n`"002`",`" a `"`r`n"

    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $xlsx = Join-Path $dir 'sparse.xlsx'
    $zip = [IO.Compression.ZipFile]::Open($xlsx, 'Create')
    $ns = 'http://schemas.openxmlformats.org/spreadsheetml/2006/main'
    $r = 'http://schemas.openxmlformats.org/officeDocument/2006/relationships'
    $p = 'http://schemas.openxmlformats.org/package/2006/relationships'
    $parts = @{
        'xl/workbook.xml' = "<workbook xmlns='$ns' xmlns:r='$r'><sheets><sheet name='Runs' sheetId='1' r:id='w'/></sheets></workbook>"
        'xl/_rels/workbook.xml.rels' = "<Relationships xmlns='$p'><Relationship Id='w' Type='$r/worksheet' Target='worksheets/data.xml'/><Relationship Id='s' Type='$r/sharedStrings' Target='sharedStrings.xml'/></Relationships>"
        'xl/sharedStrings.xml' = "<sst xmlns='$ns'><si><r><t>Run</t></r><r><t>ID</t></r></si></sst>"
        'xl/worksheets/data.xml' = "<worksheet xmlns='$ns'><sheetData><row><c r='A1' t='s'><v>0</v></c><c r='C1' t='inlineStr'><is><t>Result</t></is></c></row><row><c r='A2' t='b'><v>1</v></c><c r='C2'><f>2+2</f><v>4</v></c></row></sheetData></worksheet>"
    }
    try {
        foreach ($part in $parts.Keys) {
            $writer = New-Object IO.StreamWriter($zip.CreateEntry($part).Open(), $utf8)
            try { $writer.Write($parts[$part]) } finally { $writer.Dispose() }
        }
    } finally { $zip.Dispose() }
    Check-Conversion $xlsx "`"RunID`",`"Column_2`",`"Result`"`r`n`"TRUE`",`"`",`"4`"`r`n" 'Runs'

    foreach ($bad in @("A,B`n1,2,3", "A`n`"unterminated")) {
        [IO.File]::WriteAllText($csv, $bad, $utf8)
        $out = Join-Path $dir 'failed.csv'
        & dotnet $app $csv $out
        if ($LASTEXITCODE -eq 0 -or (Test-Path $out)) { throw "Invalid CSV accepted" }
    }
    Write-Output 'All checks passed.'
} finally {
    $resolved = (Resolve-Path -LiteralPath $dir).Path
    if ([IO.Path]::GetDirectoryName($resolved) -eq $PSScriptRoot) {
        Remove-Item -LiteralPath $resolved -Recurse -Force
    }
}
