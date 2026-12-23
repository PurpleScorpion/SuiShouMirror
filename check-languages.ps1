#Requires -Version 7.0
# Run on every build. Keep checks offline and usable without the Windows UI or an Android device.
$ErrorActionPreference='Stop'
$utf8=[Text.UTF8Encoding]::new($false,$true)
function Read-MirrorCatalog([string]$Language) {
    $file=Join-Path $PSScriptRoot "languages/$Language.tsv"
    $table=[Collections.Generic.Dictionary[string,string]]::new([StringComparer]::Ordinal)
    $lineNo=0
    foreach($line in [IO.File]::ReadAllLines($file,$utf8)){
        $lineNo++
        if(!$line -or $line.StartsWith('#')){continue}
        if($line -cnotmatch '^([A-Za-z0-9.]+)\t([^\t]+)$'){throw "$file($lineNo) Invalid language row"}
        $key=$Matches[1]
        $value=$Matches[2]
        if($key -cnotmatch '^Ui\.[A-Za-z]+\.[A-Za-z][a-zA-Z0-9]+$' -or [string]::IsNullOrWhiteSpace($value)){
            throw "$file($lineNo) Invalid label $key"
        }
        if($table.ContainsKey($key)){throw "$file($lineNo) Duplicate key $key"}
        if($Language -eq 'en' -and $value -match '[\u3400-\u9fff，。、！「」？]'){throw "$file($lineNo) Untranslated label $key"}
        if($value -match '\uFFFD' -or ($value -replace '\{\d+\}','') -match '[{}]'){throw "$file($lineNo) Invalid formatting in $key"}
        $table.Add($key,$value)
    }
    return $table
}
$zh=Read-MirrorCatalog 'zh-CN'
$en=Read-MirrorCatalog 'en'
foreach($key in $zh.Keys){
    if(!$en.ContainsKey($key)){throw "Missing English translation for $key"}
    $a=([regex]::Matches($zh[$key],'\{\d+\}|\\n').Value | Sort-Object) -join '|'
    $b=([regex]::Matches($en[$key],'\{\d+\}|\\n').Value | Sort-Object) -join '|'
    if($a -cne $b){throw "Mismatched placeholders or line breaks for $key ($a vs $b)"}
}
foreach($key in $en.Keys){
    if(!$zh.ContainsKey($key)){throw "Missing Chinese translation for $key"}
}

# Deliberately stable strings: saved preset IDs, device aliases, fixed binary metadata,
# legacy filenames, release parser tokens and the native language selectors.
$fixed=@{
    'Brands.cs'=@('荣耀','华为')
    'GameBook.cs'=@('原神','番茄小说')
    'GameSession.cs'=@('原神','番茄小说')
    'LayoutEditor.cs'=@('番茄小说')
    'Language.cs'=@('简体中文','中文')
    'Installation.cs'=@('随手投屏.lnk','随手投屏配置备份-','随手投屏 v','File:随手投屏 v')
    'Profile.cs'=@('随手投屏配置备份-')
    'OldPackages.cs'=@('便携版/随手投屏 ','便携版/使用前请读.txt','便携版/许可与第三方声明.txt','随手投屏 ',' 安装版','随手投屏安装向导','随手投屏')
    'Removal.cs'=@('随手投屏 v','随手投屏')
    'Setup.cs'=@('随手投屏安装向导','随手投屏 Windows 安装版')
    'UpdateSource.cs'=@('随手投屏 ','## 简体中文','## 下载',' 安装版','便携版/')
    'Upgrade.cs'=@('随手投屏 v')
    'Wizard.cs'=@('随手投屏','Android 无线投屏与应用快捷启动','番茄阅读')
}
$used=[Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
$source=Get-ChildItem -LiteralPath $PSScriptRoot -File | Where-Object {$_.Extension -in '.cs','.xaml' -and $_.Name -notlike '*Tests.cs'}
foreach($file in $source){
    $text=[IO.File]::ReadAllText($file.FullName,$utf8)
    foreach($match in [regex]::Matches($text,'\bUi\.[A-Za-z]+\.[A-Za-z0-9]+')){
        if(!$zh.ContainsKey($match.Value)){throw "$($file.Name) Unknown language key $($match.Value)"}
        $null=$used.Add($match.Value)
    }
    if($file.Extension -eq '.xaml'){
        if($text -match '[\u3400-\u9fff]'){throw "$($file.Name) Hard-coded Chinese in markup"}
        foreach($match in [regex]::Matches($text,'\b(?:Text|Content|Title|ToolTip|Header|AutomationProperties\.(?:Name|HelpText))="([A-Za-z][^"]*)"')){
            if($match.Groups[1].Value -cnotin 'GitHub','Gitee','CNB','Windows 10 / 11  ·  x64'){
                throw "$($file.Name) Use DynamicResource for $match"
            }
        }
        continue
    }
    foreach($line in $text.Split([char]10)){
        if($line -match '^\s*(//|Assert\()'){continue}
        if($line -match '[\u3400-\u9fff]'){
            foreach($match in [regex]::Matches($line,'"((?:\\.|[^"\\])*)"')){
                $literal=$match.Groups[1].Value
                if($literal -notmatch '[\u3400-\u9fff]' -or $literal -cin $fixed[$file.Name]){continue}
                if($file.Name -in 'OldPackages.cs','Removal.cs' -and $literal.StartsWith('^') -and $literal.EndsWith('$')){continue}
                throw "$($file.Name) Hard-coded text $literal"
            }
        }
        if($line -cmatch '(?:\b(?:Text|Title|Content|ToolTip|Header)\s*=|\b(?:Note|Info|Txt|Btn|Status|Prompt)\()\s*"[a-zA-Z][^"]+"'){
            throw "$($file.Name) Hard-coded caption $($Matches[0])"
        }
    }
}
foreach($key in $zh.Keys){
    if(!$used.Contains($key)){throw "Unused language key $key"}
}
Write-Output "Verified $($used.Count) UI strings in zh-CN and en."
