# LiteEmu

LiteEmu is a Windows desktop front end for running an Android-x86 virtual machine with QEMU. It is under active rebuild. A successful Windows build is not proof that Android boots or that a particular game is compatible.

## Windows installer

The GitHub Actions workflow produces two separate artifacts:

- `LiteEmu-Windows-Installer`: a Windows setup wizard. It lets you choose the installation folder, creates Start Menu shortcuts, optionally creates a desktop shortcut, and registers an uninstaller.
- `LiteEmu-portable-x64`: the portable application executable.

Download the installer artifact from a completed successful GitHub Actions run, extract it, and run the setup executable. The installer requires 64-bit Windows and administrator approval to install under Program Files.

## Current engine requirements

The current engine still requires external components:

- QEMU for Windows (`qemu-system-x86_64.exe` and `qemu-img.exe`)
- Android-x86 or another compatible x86 Android ISO, selected by the user
- Android Platform Tools (ADB)

The application does not yet bundle a licensed Android system image or a complete QEMU distribution. Do not assume that installing LiteEmu alone installs Android.

## Current limitations

This codebase is being rebuilt in stages. The Android setup flow still requires manual virtual-disk creation and Android installation. The rebuild branch now includes an experimental embedded display using QEMU VNC over loopback, with mouse and keyboard forwarding, automatic reconnect after a dropped display connection, and a startup splash screen. Android boot monitoring now keeps waiting if ADB is installed after the VM starts and reports readiness in the instance list. Configured key mappings are translated into single-pointer touch presses while a mapped key is held; the mapping enable switch is respected and common punctuation keys are forwarded. Simultaneous multi-touch joystick controls and low-latency native gaming input are not yet implemented. These display/input changes compile in CI but have not yet been validated against the user’s Windows/QEMU installation. 3D acceleration and compatibility with specific games are not yet verified. Some games may not run, especially those requiring unsupported graphics features or blocking virtual machines.

Do not treat the current build as a finished gaming emulator. The release gate is successful installation, repeatable Android boot, working ADB/APK installation, and hands-on testing of supported games on Windows.


## First launch

On first launch, LiteEmu opens a setup wizard to locate QEMU, qemu-img, ADB, and an Android ISO. You can continue without an ISO and choose it later in Settings. Android installation to a virtual disk is still a guided manual step; the wizard does not claim to install Android automatically.


## Automatic setup (new)

The first-run wizard now has an **Install now** button. It downloads ADB (Google), the latest QEMU for Windows (qemu.weilnetz.de) and the Android-x86 9.0 ISO, creates a virtual disk, and shows progress for each step. Run it again any time from Settings → Run auto setup. Downloads resume if interrupted. These steps compile in CI but have not been tested on a real Windows PC yet; the download URLs in `Provisioner.cs` should be checked before release. Installing Android inside the VM is still a one-time guided step.
