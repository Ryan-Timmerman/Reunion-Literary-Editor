# Development Environment Setup

Steps to prepare a Windows 11 machine for ReunionLiteraryEditor development, as decided in [WebFeatureList.md](WebFeatureList.md#development-and-test-environment). Work through them in order; each section says which phase first needs it.

Commands marked **PowerShell** run in Windows. Commands marked **Ubuntu** run inside the WSL Ubuntu terminal.

> Exact Visual Studio component names and package versions change between releases. Where a name below doesn't match exactly, pick the closest one and note the real name here so this file stays accurate.

## Summary

| # | Step | First needed by |
|---|---|---|
| 1 | Update Visual Studio and add workloads | Phase 0 |
| 2 | Confirm the .NET 11 SDK and MAUI workload | Phase 0 |
| 3 | Install WSL2 with Ubuntu 24.04 | Phase 0 |
| 4 | Set up Ubuntu: .NET, GTK4, WebKitGTK, fonts | Phase 0 |
| 5 | Install Docker Desktop (WSL2 backend) | Phase 2 (PostgreSQL tests) |
| 6 | Set up Android testing (emulator or device) | Phase 0 |
| 7 | Git settings for Windows and WSL | Before the first commit from WSL |
| 8 | PostgreSQL for running the web host | Phase 4 |
| 9 | Linux VM for release checks | End of Phase 0, then Phase 10 |
| 10 | Final verification checklist | After steps 1–6 |

---

## 1. Update Visual Studio and add workloads

1. Open **Visual Studio Installer**.
2. **Update** Visual Studio to the latest release. Targeting `net11.0` (and MAUI 11) needs a release from November 2026 or later.
3. Click **Modify** and make sure these **workloads** are checked:
   - **ASP.NET and web development**: Blazor Web App, Identity, the web host.
   - **.NET Multi-platform App UI development** (.NET MAUI): the local app for Windows and Android. This also installs the Android SDK, the Android emulator, and OpenJDK.
4. On the **Individual components** tab, make sure these are checked:
   - **.NET debugging with WSL** (or similarly named "WSL" debugging component): runs and debugs apps inside WSL from Visual Studio.
   - **Container development tools**: Docker support (used by Testcontainers and optional container debugging).
   - **Android SDK setup** and **Android Emulator** (normally included with the MAUI workload; check that they are).
   - **Git for Windows** (if you don't already have Git installed separately).
5. Click **Modify** to install, then restart Visual Studio.

## 2. Confirm the .NET 11 SDK and MAUI workload

**PowerShell:**

```powershell
dotnet --list-sdks
```

You should see an `11.0.x` SDK (you currently have `11.0.101`).

```powershell
dotnet workload list
```

`maui` (or `maui-windows` and `maui-android`) should be listed for the 11.0 SDK. If it isn't, install it (from an elevated PowerShell):

```powershell
dotnet workload install maui
```

> The MAUI Linux GTK4 backend is a NuGet package (`Microsoft.Maui.Platforms.Linux.Gtk4`), not a workload, so nothing extra is installed here for Linux. The spike adds it to the project.

## 3. Install WSL2 with Ubuntu 24.04

1. Open **PowerShell as Administrator** and run:

   ```powershell
   wsl --install -d Ubuntu-24.04
   ```

   This enables the "Virtual Machine Platform" and "Windows Subsystem for Linux" features and installs Ubuntu.
2. **Restart Windows** when asked.
3. After the restart, the Ubuntu window opens (or start **Ubuntu 24.04** from the Start menu). Create your Linux **username and password** when prompted. This password is used for `sudo` inside Ubuntu.
4. Back in PowerShell, check that WSL is up to date and Ubuntu is running as WSL **version 2**:

   ```powershell
   wsl --update
   ```

   ```powershell
   wsl -l -v
   ```

   `Ubuntu-24.04` should show `VERSION 2`.
5. Optional: make Ubuntu the default distribution:

   ```powershell
   wsl --set-default Ubuntu-24.04
   ```

WSLg (Linux GUI app support) comes with WSL on Windows 11; there's nothing separate to install.

## 4. Set up Ubuntu: .NET, GTK4, WebKitGTK, fonts

All commands in this section run in the **Ubuntu** terminal.

1. Update the package lists and installed packages:

   ```bash
   sudo apt update && sudo apt upgrade -y
   ```

2. Install the runtime libraries the GTK4 build of the local app needs, plus fonts:

   ```bash
   sudo apt install -y libgtk-4-1 libwebkitgtk-6.0-4 fonts-dejavu fonts-noto-core
   ```

3. Install the **.NET 11 SDK** inside Ubuntu. Use Microsoft's official install script (Ubuntu's own package feeds may not carry .NET 11 yet):

   ```bash
   curl -sSL https://dot.net/v1/dotnet-install.sh -o ~/dotnet-install.sh
   chmod +x ~/dotnet-install.sh
   ~/dotnet-install.sh --channel 11.0
   ```

   Then add it to your `PATH` permanently:

   ```bash
   echo 'export DOTNET_ROOT=$HOME/.dotnet' >> ~/.bashrc
   echo 'export PATH=$PATH:$HOME/.dotnet:$HOME/.dotnet/tools' >> ~/.bashrc
   source ~/.bashrc
   dotnet --list-sdks
   ```

   `~/.bashrc` only applies to interactive terminals. Visual Studio's WSL launch profile uses a non-interactive shell, so also link `dotnet` into a folder that's always on the `PATH`:

   ```bash
   sudo ln -sf "$HOME/.dotnet/dotnet" /usr/local/bin/dotnet
   ```

   > Check first whether `sudo apt install dotnet-sdk-11.0` works on Ubuntu 24.04; if it does, prefer it, because `apt upgrade` then keeps .NET updated. Don't mix both methods.

4. Check that Linux GUI apps open on your Windows desktop:

   ```bash
   sudo apt install -y gnome-text-editor
   gnome-text-editor &
   ```

   A text editor window should appear on the Windows desktop. Close it afterwards.

5. **If WebKitGTK windows later show up blank or flicker** (when running the app in the spike), add these to `~/.bashrc` and try again:

   ```bash
   echo 'export WEBKIT_DISABLE_DMABUF_RENDERER=1' >> ~/.bashrc
   source ~/.bashrc
   ```

   If that's not enough, also add `export WEBKIT_DISABLE_COMPOSITING_MODE=1`.

## 5. Install Docker Desktop (WSL2 backend)

Needed by the `Testcontainers.PostgreSql` tests from Phase 2 onward (they start a real PostgreSQL in a container), whether the tests run on Windows or in WSL.

1. Download and install **Docker Desktop for Windows** from docker.com. Docker Desktop is free for personal use and small businesses; check the current terms.
2. During setup, choose the **WSL 2 based engine** (not Hyper-V).
3. Open Docker Desktop › **Settings**:
   - **General:** "Use the WSL 2 based engine" is on.
   - **Resources › WSL integration:** turn on integration for **Ubuntu-24.04**.
4. Verify from **PowerShell**:

   ```powershell
   docker run --rm hello-world
   ```

   and from **Ubuntu**:

   ```bash
   docker run --rm hello-world
   ```

   Both should print "Hello from Docker!".

## 6. Set up Android testing

Choose an emulator, a physical device, or both.

**Emulator:**
1. Enable hardware acceleration: open **Turn Windows features on or off** and check **Windows Hypervisor Platform** (and **Hyper-V** if available), then restart.
2. In Visual Studio: **Tools › Android › Android Device Manager** › **New**. Pick a recent Pixel phone and/or tablet profile with a recent Android API level, and create it.
3. Start the emulator once from the Device Manager to check that it boots.

**Physical device:**
1. On the phone or tablet: **Settings › About › tap "Build number" seven times** to enable Developer options.
2. In **Developer options**, turn on **USB debugging**.
3. Connect it by USB and accept the "Allow USB debugging" prompt on the device. It should then appear in Visual Studio's run target list.

## 7. Git settings for Windows and WSL

The repository is cloned on Windows with `core.autocrlf=true`. If you ever commit from inside WSL, configure Git there so line endings don't flip:

**Ubuntu:**

```bash
git config --global core.autocrlf input
git config --global user.name "Your Name"
git config --global user.email "you@example.com"
```

> A `.gitattributes` file in the repository (planned for Phase 1) will make line endings consistent regardless of these settings.

## 8. PostgreSQL for running the web host (Phase 4)

The automated tests get PostgreSQL from Docker (step 5). For running `Host.Web` by hand during development, either:

- **Option A — Docker** (no install): run PostgreSQL as a container when needed:

  ```powershell
  docker run -d --name reunion-dev-pg -e POSTGRES_PASSWORD=postgres -p 5432:5432 postgres:17
  docker exec reunion-dev-pg psql -U postgres -c "CREATE ROLE reunion_owner LOGIN PASSWORD 'reunion_dev_pw' CREATEROLE" -c "CREATE DATABASE reunion_dev OWNER reunion_owner"
  ```

  Later: `docker stop reunion-dev-pg` / `docker start reunion-dev-pg` (the data stays in the container until `docker rm`).
- **Option B — install in Ubuntu:**

  ```bash
  sudo apt install -y postgresql
  sudo service postgresql start
  sudo -u postgres psql -c "CREATE ROLE reunion_owner LOGIN PASSWORD 'reunion_dev_pw' CREATEROLE" -c "CREATE DATABASE reunion_dev OWNER reunion_owner"
  ```

The server must **not** connect as a superuser (it refuses to start): it connects as an ordinary owner role (`reunion_owner`, which needs `CREATEROLE` the first time so the migration can create the `reunion_app` role) and runs as `reunion_app` (A.11). The `PostgreSQL` launch profile already uses these names; change `ConnectionStrings__Reunion` in `Properties/launchSettings.json` if yours differ.

## 9. Linux VM for release checks

Not needed for day-to-day work. Set it up near the end of Phase 0 (to try the GTK4 build once on a real desktop) and again for Phase 10 (packaging and the LXC install script).

1. Enable **Hyper-V** (Turn Windows features on or off) and restart, or use another hypervisor you prefer. Hyper-V and WSL2 work side by side.
2. In **Hyper-V Manager › Quick Create**, choose **Ubuntu 24.04 LTS** (or download a desktop ISO of Ubuntu 24.04 or Fedora 40+).
3. In the VM, install the same packages as step 4 (GTK4, WebKitGTK 6, fonts) and the .NET 11 runtime.
4. If the app's window is blank in the VM, use the step 4.5 environment variables, or enable more graphics resources for the VM.

For Phase 10 you can alternatively test the install script in a **Proxmox test LXC container**.

## 10. Final verification checklist

| Check | How | Expected |
|---|---|---|
| Visual Studio is current with the needed workloads | Visual Studio Installer | ASP.NET and web development, .NET MAUI installed; no pending update |
| .NET 11 SDK on Windows | PowerShell: `dotnet --list-sdks` | `11.0.x` listed |
| MAUI workload | PowerShell: `dotnet workload list` | `maui` listed |
| WSL2 Ubuntu | PowerShell: `wsl -l -v` | `Ubuntu-24.04`, version 2 |
| .NET 11 SDK in Ubuntu | Ubuntu: `dotnet --list-sdks` | `11.0.x` listed |
| Linux GUI apps | Ubuntu: `gnome-text-editor &` | Window appears on the Windows desktop |
| Docker | PowerShell and Ubuntu: `docker run --rm hello-world` | "Hello from Docker!" in both |
| Android | Visual Studio run target list | Emulator and/or device listed and starts |

Two checks happen in the Phase 0 spike rather than here, because they need a project to try:
- Visual Studio's **WSL launch profile** can run and debug the GTK4 app inside WSL.
- **Test Explorer** can run tests inside WSL through a `testenvironments.json` file.
