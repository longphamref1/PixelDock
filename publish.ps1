# Rebuilds PixelDock as a standalone single-file exe in .\publish
# Run this after making code changes, then just re-launch the existing desktop shortcut.
dotnet publish "$PSScriptRoot\PixelDock\PixelDock.csproj" `
    -c Release -r win-x64 --self-contained true `
    -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true `
    -o "$PSScriptRoot\publish"
