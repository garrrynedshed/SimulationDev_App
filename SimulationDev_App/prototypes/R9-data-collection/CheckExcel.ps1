param([string]$File = "build-evidence/slice2/excel-on-this-pc.csv")
$ErrorActionPreference = 'Stop'
$path = (Resolve-Path -LiteralPath $File).Path
$excel = New-Object -ComObject Excel.Application
try {
    $excel.Visible = $false
    $excel.DisplayAlerts = $false
    $excel.AutomationSecurity = 3
    $book = $excel.Workbooks.Open($path, 0, $true)
    try {
        $sheet = $book.Worksheets.Item(1)
        $used = $sheet.UsedRange
        if ($used.Rows.Count -ne 2 -or $used.Columns.Count -ne 6) { throw 'Unexpected row or column count.' }
        if ($sheet.Cells.Item(1,5).Value2 -ne 'Weight (kg)' -or $sheet.Cells.Item(2,5).Value2 -ne 2.5) { throw 'Number or heading differs.' }
        if ($null -ne $sheet.Cells.Item(2,4).Value2) { throw 'Unset value is populated.' }
        $cell = $sheet.Cells.Item(2,6)
        if ($cell.HasFormula -or $cell.Value2 -notin @('=x;"y"', '''=x;"y"')) { throw 'Formula-like text differs or is active.' }
        "Excel $($excel.Version) opened the regional CSV. Two rows, six columns, numeric weight 2.5, blank unset value, quoted text preserved, HasFormula=False."
    } finally { $book.Close($false) }
} finally { $excel.Quit() }
