[CmdletBinding()]
param([string]$NAudioPackage)
$ErrorActionPreference='Stop'
$packageHash='E4A80EED41DAD794695F9C114432DE4667D20BDFA80825AA94D159708CF29217'
$dllHash='BC4BACC3B8B28D898F1671B79F216CCA439F95EB60CD32D3E3ECAFBECAC42780'
$target=Join-Path $PSScriptRoot 'NAudio.dll'
function Assert-PackageHash([string]$Path,[string]$Expected){
    if((Get-FileHash -Algorithm SHA256 -LiteralPath $Path).Hash -ne $Expected){
        throw "SHA-256 不符，已停止构建。请检查 $Path"
    }
}
if(-not (Test-Path -LiteralPath $target -PathType Leaf)){
    $download=$null
    $tempDll=$target+'.'+[guid]::NewGuid().ToString('N')+'.tmp'
    try{
        if(-not $NAudioPackage){
            $download=[IO.Path]::GetTempFileName()
            [Net.ServicePointManager]::SecurityProtocol=[Net.SecurityProtocolType]::Tls12
            Invoke-WebRequest -UseBasicParsing -Uri 'https://api.nuget.org/v3-flatcontainer/naudio/1.10.0/naudio.1.10.0.nupkg' -OutFile $download
            $NAudioPackage=$download
        }
        $file=(Resolve-Path -LiteralPath $NAudioPackage).ProviderPath
        Assert-PackageHash $file $packageHash
        Add-Type -AssemblyName System.IO.Compression.FileSystem
        $zip=[IO.Compression.ZipFile]::OpenRead($file)
        try{
            $entry=$zip.GetEntry('lib/net35/NAudio.dll')
            if($null -eq $entry){throw '压缩包缺少 NAudio.dll'}
            [IO.Compression.ZipFileExtensions]::ExtractToFile($entry,$tempDll,$false)
        }finally{$zip.Dispose()}
        Assert-PackageHash $tempDll $dllHash
        [IO.File]::Move($tempDll,$target)
    }finally{
        if($download){[IO.File]::Delete($download)}
        if([IO.File]::Exists($tempDll)){[IO.File]::Delete($tempDll)}
    }
}
Assert-PackageHash $target $dllHash
& (Join-Path $PSScriptRoot '源码\编译.ps1')
Write-Output (Join-Path $PSScriptRoot '说呗.exe')
