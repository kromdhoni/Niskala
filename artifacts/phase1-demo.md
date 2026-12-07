# Phase 1 — Catatan demo manual

Tanggal: 2026-12-08 · Mesin referensi: Windows 11 Pro 26300, .NET 10.0.404

## Smoke run (otomatis, controller)

- `Niskala.Desktop.exe` dijalankan dari build Debug.
- **Window muncul**: judul `NISKALA - Buat Vault`, handle valid, proses tetap hidup.
- Jalur startup benar: `%LOCALAPPDATA%\NiskalaData` belum berisi vault → layar **Create Vault** tampil (bukan Unlock).
- Log Serilog menulis di `NiskalaData\logs\niskala-YYYYMMDD.log`; hanya event, tanpa rahasia/path sensitif.
- Ditutup tanpa membuat vault; tidak ada artefak vault tertinggal.

## Alur lengkap (create → salin recovery key → lock → unlock → recovery)

**Upaya otomatisasi UIA dihentikan** (2026-12-08): pencarian elemen UIA rapuh di environment ini
(judul window ber-em-dash, AutomationId PasswordBox tidak terekspose konsisten, dan app process
exit tanpa jejak log pada satu percobaan). Dihentikan sebelum memakan anggaran sesi — sesuai mode CEPAT.
Bukti sisi logika tetap kuat: test integrasi ViewModel menjalankan alur penuh create → commit →
unlock → recovery → lock → idle → delay terhadap `VaultService` asli (Argon2 parameter produksi,
header nyata di disk). Konfirmasi visual menjadi tugas human partner (bukti visual hibrida, spec §11).

Cara mencoba manual:

```
dotnet run --project src/Niskala.Desktop
```

1. Isi password ≥ 12 karakter + konfirmasi → **Buat vault**.
2. Layar Recovery Key (tampil sekali) → **Salin** bila perlu → ketik ulang grup 1, 4, 8 → centang → **Selesaikan pembuatan vault**.
3. Shell terbuka; tunggu 5 menit idle / tekan **Ctrl+L** / klik **Kunci** → kembali ke layar Unlock.
4. Salah password → pesan generik; ulangi → countdown delay 1/2/4/8/16/30 s.
5. Tautan **Gunakan Recovery Key** → tempel key → **Pulihkan** → Shell.

## Catatan

- Audit log Phase 1 disimpan di `NiskalaData\audit\audit.log` (global, bukan per-vault) — deviasi kecil dari
  `vaults\<id>\audit\`, dicatat karena `AuditLog` dibuat sebelum vaultId diketahui. Keputusan: terima untuk P1,
  revisit saat multi-vault (P2).
