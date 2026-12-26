# Pantau Listrik

Aplikasi Windows untuk memantau pemakaian listrik PC: daya saat ini (watt), pemakaian (kWh), dan biaya dalam rupiah.

## Unduh

**[Unduh PantauListrik.exe](https://github.com/Tama-G0/Monitoring-Listrik/raw/main/unduhan/PantauListrik.exe)** (versi 1.3.0, 51 MB, Windows 10/11 64-bit)

Klik dua kali untuk menjalankan, tanpa instalasi. Windows SmartScreen mungkin menampilkan peringatan karena file ini belum ditandatangani. Pilih "More info", lalu "Run anyway".

SHA-256: `3528d11d96701c5a7f409e762f0163e36b35163bd11b86b9b820d513e8b90af4`

## Fitur

- Daya saat ini, rincian per komponen, dan grafik 10 menit terakhir
- kWh dan biaya hari ini, bulan ini, serta perkiraan sebulan
- Riwayat per jam, hari, dan bulan, dengan ekspor CSV
- Pilihan tarif PLN (Desember 2026), tarif sendiri, dan pajak penerangan jalan
- Tetap mencatat dari ikon di dekat jam saat jendela ditutup
- Tema terang dan gelap mengikuti Windows

## Seberapa akurat?

Angka total adalah perkiraan. Untuk hasil yang benar-benar akurat, gunakan wattmeter di stopkontak.

| Bagian | Sumber angka |
| --- | --- |
| Prosesor | Energy Meter Windows, atau sensor lewat driver [PawnIO](https://pawnio.eu/) dengan izin administrator. Bila keduanya tidak ada, diestimasi dari beban CPU dan TDP |
| Kartu grafis | Sensor kartu grafis. Bila tidak ada, diestimasi dari beban dan TDP |
| Komponen lain, efisiensi PSU, monitor | Angka di Setelan |
| Laptop saat memakai baterai | Laju pemakaian baterai |

Pemakaian hanya dicatat selama aplikasi berjalan.

## Build

Perlu [.NET SDK 10](https://dotnet.microsoft.com/download).

```
dotnet publish src -c Release -o out
```

Hasilnya satu file, `out/PantauListrik.exe`, untuk Windows 10/11 64-bit tanpa instalasi .NET.

Uji hitungan:

```
dotnet run --project tests
```

Opsi baris perintah: `--demo` (data contoh), `--tray` (mulai tersembunyi), `--data <folder>` (lokasi data), `--diag <file>` (tulis laporan sensor lalu keluar).

## Data

Setelan dan riwayat disimpan di `%AppData%\PantauListrik` dan tidak dikirim ke mana pun.

## Pustaka

Sensor dibaca dengan [LibreHardwareMonitorLib](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor) (MPL-2.0).
