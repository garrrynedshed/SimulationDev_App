# Legacy table import

Use this standalone command to turn a delimited file or an Excel worksheet into a named-column CSV for personal process research. It opens the source read-only and requires a new output path. It has no application or NuGet package dependencies.

## Run

From the repository root with the .NET 11 SDK installed, run one of the following commands. The output directory must already exist.

```powershell
dotnet run --project tools/legacy-import -- "observations.tsv" "observations.normalized.csv"
dotnet run --project tools/legacy-import -- "timings.csv" "timings.normalized.csv"
dotnet run --project tools/legacy-import -- "process.xlsx" "runs.normalized.csv" "Trial runs"
```

For XLSX the optional final argument is an exact, case-sensitive worksheet name. Omitting it selects the first workbook tab, including a hidden one. If that tab is a chart sheet, supply a worksheet name.

## How the table is interpreted

- The first record with at least one nonempty value supplies the column names and table width. Headers are trimmed. A blank in column 3 becomes `Column_3`. Names that collide with an earlier name, ignoring case, receive the first available suffix starting at `_2`.
- Data values retain their whitespace and textual representation. Short rows receive empty trailing fields. Wider rows fail so a header mismatch cannot silently discard data. Records containing only empty values are skipped. A header-only input produces a header-only output.
- CSV uses commas and TSV uses tabs. Both accept double-quoted fields, doubled quotes, and embedded line breaks. Input text defaults to UTF-8 and supports BOM-marked Unicode. Convert legacy code pages or other delimiters before import.
- XLSX reads ordinary transitional Open XML worksheets, including shared strings, inline text, sparse cells, and cached formula values. A formula without a cached value fails. A workbook's cached value can be stale. Boolean values become `TRUE` or `FALSE`. Errors retain their Excel error text. Numeric cells retain the stored number, so a formatted date can appear as an Excel serial and a numeric identifier can lose its displayed leading zeros. Styles, merged-cell fill, filters, and hidden-row visibility are ignored.
- Use one rectangular table per source or selected sheet. Titles, units, notes, and multiple tables require preparation. The command holds the selected data in memory and limits each workbook XML part it reads to 32 million characters. Encrypted workbooks and binary Excel formats are unsupported.

## Verification

The command writes a temporary UTF-8 CSV alongside the destination, quotes every field, then reopens the stream and parses it. It compares every normalized header and data value, row count, and row width before publishing the file. Success prints data-row and column counts and exits with code 0. A failure reports the reason and returns a nonzero code. Verification covers the conversion, including padding and header renaming. Research-specific checks such as units, date interpretation, and identifier semantics belong to the person using the data.

To run the included PowerShell checks from the repository root:

```powershell
dotnet build tools/legacy-import
./tools/legacy-import/verify.ps1
```

The checks compare expected CSV text for all three formats, hash the sources before and after conversion, and exercise overwrite refusal and malformed input.
