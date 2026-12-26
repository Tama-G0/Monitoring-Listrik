# Pantau Listrik

Aplikasi Windows untuk memantau pemakaian listrik PC: daya saat ini (watt), pemakaian (kWh), dan biaya dalam rupiah.

## Unduh

**[Unduh PantauListrik.exe](https://github.com/Tama-G0/Monitoring-Listrik/raw/main/unduhan/PantauListrik.exe)** (versi 1.6.1, 51 MB, Windows 10/11 64-bit)

Klik dua kali untuk menjalankan, tanpa instalasi. Windows SmartScreen mungkin menampilkan peringatan karena file ini belum ditandatangani. Pilih "More info", lalu "Run anyway".

SHA-256: `69c12ea0b139381e274d7395c0dc420f0cc1ea1e829fb2c65153d3ef4b583760`

## Fitur

- Daya saat ini, rincian per komponen, dan grafik 10 menit terakhir
- kWh dan biaya hari ini, bulan ini, serta perkiraan sebulan
- Riwayat per jam, hari, dan bulan, dengan ekspor CSV
- Perkiraan pemakaian per aplikasi dan game
- Watt saat ini di taskbar semua monitor, di sebelah area jam
- Pembaruan otomatis tanpa instal ulang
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

Pemakaian per aplikasi dibagi dari porsi CPU dan kartu grafis yang dipakai tiap aplikasi, di atas daya saat PC menganggur. Sisanya ditampilkan sebagai daya dasar PC.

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

Setelan, riwayat, dan daftar aplikasi disimpan di `%AppData%\PantauListrik` dan tidak dikirim ke mana pun. Aplikasi hanya menghubungi GitHub untuk memeriksa dan mengunduh versi baru. Ini bisa dimatikan di Setelan.

## Merilis versi baru

1. Naikkan `Version` di `src/PantauListrik.csproj`, build, lalu salin hasilnya ke `unduhan/PantauListrik.exe` dan commit.
2. Pada commit berikutnya, isi `unduhan/versi.json` dengan nomor versi, SHA-256 file, dan alamat unduhan yang memakai hash commit langkah 1.
3. Push keduanya bersamaan. Aplikasi yang terpasang memeriksa `versi.json` 20 detik setelah dibuka, lalu setiap 6 jam.

## Pustaka

Sensor dibaca dengan [LibreHardwareMonitorLib](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor) (MPL-2.0).
