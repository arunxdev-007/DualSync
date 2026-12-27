param([Parameter(Mandatory)]$Identity,[Parameter(Mandatory)]$Publisher,[Parameter(Mandatory)]$PublisherName,[Parameter(Mandatory)]$MakeAppx,$Dotnet='dotnet')
$ErrorActionPreference='Stop'
$root=Split-Path $PSScriptRoot
$app="$root/src/DualSync.App"
$stage="$root/artifacts/store-$([guid]::NewGuid())"
& $Dotnet publish $app -c Release -r win-x64 --self-contained -p:StoreBuild=true -p:DebugType=None -o $stage
if($LASTEXITCODE){throw 'Publish failed'}
$version=([xml](Get-Content "$app/DualSync.App.csproj" -Raw)).Project.PropertyGroup.Version
Add-Type -AssemblyName System.Drawing
$icon=[Drawing.Icon]::new("$app/Assets/DualSync.ico",256,256)
$image=$icon.ToBitmap()
foreach($n in 44,50,150){
    $logo=[Drawing.Bitmap]::new($image,$n,$n)
    $logo.Save("$stage/Assets/Logo$n.png",[Drawing.Imaging.ImageFormat]::Png)
    $logo.Dispose()
}
$image.Dispose()
$icon.Dispose()
$Identity=[Security.SecurityElement]::Escape($Identity)
$Publisher=[Security.SecurityElement]::Escape($Publisher)
$PublisherName=[Security.SecurityElement]::Escape($PublisherName)
@"
<Package xmlns="http://schemas.microsoft.com/appx/manifest/foundation/windows10"
 xmlns:uap="http://schemas.microsoft.com/appx/manifest/uap/windows10"
 xmlns:rescap="http://schemas.microsoft.com/appx/manifest/foundation/windows10/restrictedcapabilities" IgnorableNamespaces="uap rescap">
 <Identity Name="$Identity" Publisher="$Publisher" Version="$version.0" ProcessorArchitecture="x64"/>
 <Properties><DisplayName>DualSync</DisplayName><PublisherDisplayName>$PublisherName</PublisherDisplayName><Logo>Assets\Logo50.png</Logo></Properties>
 <Dependencies><TargetDeviceFamily Name="Windows.Desktop" MinVersion="10.0.19041.0" MaxVersionTested="10.0.26100.0"/></Dependencies>
 <Resources><Resource Language="en-us"/></Resources>
 <Applications>
  <Application Id="DualSync" Executable="DualSync.App.exe" EntryPoint="Windows.FullTrustApplication">
   <uap:VisualElements DisplayName="DualSync" Description="Route audio to multiple outputs" BackgroundColor="transparent" Square150x150Logo="Assets\Logo150.png" Square44x44Logo="Assets\Logo44.png"/>
  </Application>
 </Applications>
 <Capabilities><rescap:Capability Name="runFullTrust"/></Capabilities>
</Package>
"@ | Set-Content "$stage/AppxManifest.xml" -Encoding utf8
& $MakeAppx pack /d $stage /p "$stage.msix" /o
if($LASTEXITCODE){throw 'MSIX packaging failed'}
