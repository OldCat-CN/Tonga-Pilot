# The full UI smoke verifies the default 1280x820 layout. GitHub-hosted
# Windows runners start with a 1024x768 display, where MainWindow is clamped
# to the work area and no longer represents its default window. Raise the
# display before verify.ps1 and fail loudly if the change did not take effect.
$ErrorActionPreference = 'Stop'
$width = 1920
$height = 1080

try {
    Set-DisplayResolution -Width $width -Height $height -Force
}
catch {
    throw "Could not set the GitHub-hosted Windows runner display to ${width}x${height}: $($_.Exception.Message)"
}

Add-Type -AssemblyName System.Windows.Forms
$bounds = [System.Windows.Forms.Screen]::PrimaryScreen.Bounds
Write-Host "Primary screen: $($bounds.Width)x$($bounds.Height)"
if ($bounds.Width -ne $width -or $bounds.Height -ne $height) {
    throw "Display resolution is $($bounds.Width)x$($bounds.Height); expected ${width}x${height} before running the default-window UI smoke."
}
