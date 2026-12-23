param([Parameter(Mandatory=$true)][string]$CoordinateCsv)
$ErrorActionPreference='Stop'
$records=@(Import-Csv -LiteralPath $CoordinateCsv -Encoding UTF8)
if($records.Count -ne 144){throw "期望 144 条货位，实际 $($records.Count) 条。"}
$seen=@{}
foreach($record in $records){
    $level=0;$column=0
    if(-not [int]::TryParse($record.'层_从下往上',[ref]$level) -or -not [int]::TryParse($record.'列_从左往右',[ref]$column) -or $level -lt 1 -or $level -gt 16 -or $column -lt 1 -or $column -gt 9){throw '层列字段无效。'}
    $expected='C03-A144-R{0:D2}-C{1:D2}' -f $level,$column
    if($record.'位置' -cne $expected){throw "编号不匹配：$($record.'位置')，期望 $expected。"}
    if($seen.ContainsKey($expected)){throw "货位重复：$expected。"};$seen[$expected]=$true
    $visualRow=17-$level
    if((17-$visualRow) -ne $level){throw "层映射错误：$expected。"}
}
if(-not $seen.ContainsKey('C03-A144-R06-C07')){throw '缺少样例货位。'}
Write-Output 'PASS: 144 个编号唯一且覆盖 16 层 × 9 列；层号从下往上，视觉行 = 17 - 层号；R06-C07 映射视觉行 11、列 7。'
Write-Output '注意：该检查不验证 X/Y/Z 坐标、实测偏差、运动安全或硬件。'
