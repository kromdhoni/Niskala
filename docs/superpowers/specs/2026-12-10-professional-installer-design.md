# NISKALA — Desain Installer Profesional (v1.0.3)

Tanggal: 2026-12-10

## Intent
Mengganti installer senyap menjadi wizard profesional untuk 10 fitur yang diminta pengguna: Welcome, (tanpa License — aplikasi pribadi), Custom folder, Desktop shortcut, Start Menu shortcut, Publisher info, Version info, Progress, Uninstaller, Data preservation.

## Goals
- Wizard standar Windows Installer memakai `WixUI_InstallDir` (extension sudah tersedia: `WixUIExtension.dll`).
- Dialog License **dilewati** (sesuai keputusan pengguna).
- Folder instalasi bisa dipilih user (`WIXUI_INSTALLDIR` → `INSTALLDIR`).
- Shortcut Desktop + Start Menu dengan registry keypath HKCU (lolos ICE38/43).
- Shortcut "Uninstall Niskala" di Start Menu.
- Publisher & Version tampil di Add/Remove Programs (ARP properties).
- Progress bar bawaan WixUI.
- Data di `%LOCALAPPDATA%\Niskala\` TIDAK dihapus saat uninstall.

## Non-goals
- Tidak mengubah format data/header vault.
- Tidak menambah license RTF.
- Tidak mengganti WiX dengan Burn/WPF custom installer.

## Constraints
- `UpgradeCode` tetap `7C3A1F2E-8B4D-4E1A-9C3F-5D6B7E8F9A0B`.
- Versi naik 1.0.2.0 → 1.0.3.0.
- Semua 195 tes harus tetap lulus.

## Approaches
- **A (dipilih): WixUI_InstallDir + override sequence untuk skip License.** Paling sedikit risiko, memakai extension yang sudah ada.
- B (ditolak): Burn bootstrapper — terlalu kompleks.
- C (ditolak): custom WPF installer — membuang keandalan MSI.

## Implementasi
1. `WixUIExtension` direferensikan di candle.exe + light.exe.
2. `<UIRef Id="WixUI_InstallDir" />` + `<Property Id="WIXUI_INSTALLDIR" Value="INSTALLDIR" />`.
3. `InstallUISequence`: `LicenseAgreementDlg` di-skip.
4. Tambah `DesktopFolder`, `ApplicationProgramsFolder`, komponen shortcut dengan `RegistryValue` HKCU sebagai KeyPath.
5. ARP properties: `ARPPRODUCTICON`, `ARPINSTALLLOCATION`, `ARPCOMMENTS` (versi), `ARPCONTACT`/Manufacturer.
6. `RemoveFolder` hanya untuk folder shortcut Start Menu; tidak ada referensi ke `%LOCALAPPDATA%`.
7. Build + uji: verifikasi wizard muncul, uninstall tidak menghapus data.
