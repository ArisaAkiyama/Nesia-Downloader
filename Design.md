# DESIGN.md — Nesia Downloader

Aplikasi desktop Windows untuk mengunduh konten dari Instagram, TikTok, X (Twitter), YouTube Music, dan YouTube. Desain sederhana, bersih, dominan putih dengan aksen biru laut. Fokus pada satu alur: tempel tautan, pilih opsi, unduh.

---

## 1. Ringkasan Produk

- **Nama aplikasi:** Nesia Downloader
- **Platform:** Windows 10/11 (aplikasi desktop, bukan web, bukan mobile)
- **Ukuran jendela default:** 1280 x 800 px. Minimum 960 x 640 px.
- **Bahasa antarmuka:** Indonesia
- **Karakter visual:** Tenang, lapang, modern, ringan. Banyak ruang putih, sedikit elemen, satu warna aksen.
- **Prinsip:**
  1. Satu layar, satu tugas.
  2. Tautan menentukan tampilan: aplikasi mendeteksi platform dari tautan lalu membuka UI yang sesuai.
  3. Pengaturan hanya yang penting.
  4. Tidak ada iklan, banner promosi, atau elemen dekoratif berlebihan.

---

## 2. Palet Warna

Hanya satu keluarga warna aksen: **biru laut**. Latar selalu putih.

| Peran | Nama | Hex |
|---|---|---|
| Aksen utama | Biru Laut | `#0A6C8F` |
| Aksen hover | Biru Laut Tua | `#08566F` |
| Aksen tekan | Biru Laut Gelap | `#064559` |
| Aksen lembut (latar item aktif, chip) | Biru Buih | `#E6F3F8` |
| Aksen sangat lembut (hover baris) | Biru Kabut | `#F2F9FC` |
| Latar jendela | Putih | `#FFFFFF` |
| Latar sidebar | Putih Pasir | `#F7FAFC` |
| Garis / border | Abu Garis | `#E3EAF0` |
| Teks utama | Tinta Laut | `#0F1F2B` |
| Teks sekunder | Abu Tinta | `#5B6B78` |
| Teks nonaktif | Abu Pudar | `#9AA7B2` |
| Sukses | Hijau Karang | `#1E9E6A` |
| Peringatan | Kuning Pasir | `#D99A00` |
| Galat | Merah Karang | `#D64545` |

**Aturan penggunaan warna**
- Tombol utama (Unduh) selalu biru laut solid dengan teks putih.
- Tombol sekunder: putih, border abu garis, teks tinta laut.
- Item sidebar aktif: latar biru buih, teks dan ikon biru laut, garis vertikal 3 px biru laut di tepi kiri.
- Ikon platform memakai satu warna (biru laut atau abu tinta). Jangan memakai warna merek asli (pink Instagram, merah YouTube, dsb.) agar tampilan tetap seragam.
- Bar progres: jalur `#E3EAF0`, isi `#0A6C8F`. Selesai: isi `#1E9E6A`.
- Tidak memakai gradasi, kecuali gradasi sangat halus biru buih ke putih untuk area kosong (empty state), itu pun opsional.

---

## 3. Tipografi

Font: **Segoe UI Variable** (bawaan Windows). Cadangan: Segoe UI, Inter.

| Gaya | Ukuran / Tinggi baris | Berat | Pemakaian |
|---|---|---|---|
| Judul halaman | 24 / 32 | Semibold (600) | Judul area konten |
| Judul bagian | 16 / 24 | Semibold (600) | Judul kartu, grup pengaturan |
| Badan | 14 / 20 | Regular (400) | Teks umum |
| Badan tebal | 14 / 20 | Semibold (600) | Label, judul item daftar |
| Keterangan | 12 / 16 | Regular (400) | Ukuran file, waktu, hint |
| Tombol | 14 / 20 | Semibold (600) | Semua tombol |

Judul aplikasi "Nesia Downloader" di sidebar: 18 / 24, Semibold, biru laut.

---

## 4. Tata Letak, Spasi, dan Bentuk

- **Grid spasi:** kelipatan 4 px (4, 8, 12, 16, 24, 32).
- **Padding area konten:** 32 px.
- **Radius sudut:** tombol dan input 8 px, kartu 12 px, chip 999 px (pil).
- **Border:** 1 px `#E3EAF0`.
- **Bayangan:** hampir tidak ada. Kartu cukup border tipis. Hanya dialog dan menu dropdown memakai bayangan lembut `0 8px 24px rgba(15,31,43,0.08)`.
- **Ikon:** garis tipis (stroke 1.5 px), gaya Fluent atau Lucide, ukuran 20 px (sidebar) dan 16 px (di dalam komponen).

### Kerangka halaman

```
+----------------------------------------------------------------+
| Title bar Windows (putih): logo kecil + "Nesia Downloader"    |
+----------------+-----------------------------------------------+
| SIDEBAR 240 px |  AREA KONTEN                                   |
|                |                                                |
| Nesia          |  [ Kolom tempel tautan                 ] [Cek] |
| Downloader     |                                                |
|                |  Konten sesuai platform / antrean / riwayat    |
| PLATFORM       |                                                |
|  Instagram     |                                                |
|  TikTok        |                                                |
|  X (Twitter)   |                                                |
|  YouTube Music |                                                |
|  YouTube       |                                                |
|                |                                                |
| UNDUHAN        |                                                |
|  Antrean   (3) |                                                |
|  Riwayat       |                                                |
|  Selesai       |                                                |
|                |                                                |
| ------------   |                                                |
|  Pengaturan    |                                                |
+----------------+-----------------------------------------------+
```

---

## 5. Sidebar

Lebar tetap 240 px, latar Putih Pasir `#F7FAFC`, border kanan 1 px abu garis.

**Atas:** logo kecil (ikon panah unduh dalam kotak bulat biru laut 28 px) + teks "Nesia Downloader".

**Grup "PLATFORM"** (label kecil 12 px, huruf kapital, abu tinta):
1. Instagram
2. TikTok
3. X (Twitter)
4. YouTube Music
5. YouTube

**Grup "UNDUHAN":**
1. Antrean (dengan lencana angka biru laut jika ada item aktif)
2. Riwayat
3. Selesai

**Bawah (menempel di dasar):** Pengaturan.

**Perilaku item:** tinggi 40 px, padding 12 px, ikon 20 px + label 14 px. Hover: latar biru kabut. Aktif: latar biru buih, teks biru laut, garis vertikal 3 px di kiri.

**Perilaku utama:** klik manual pada platform membuka UI platform tersebut. Menempel tautan di platform mana pun otomatis berpindah ke platform yang sesuai (lihat bagian 6).

---

## 6. Deteksi Tautan Otomatis (inti alur)

Di bagian atas area konten semua halaman platform ada **Kolom Tautan**.

- Input lebar penuh, tinggi 48 px, radius 8 px, placeholder: "Tempel tautan di sini…".
- Tombol di kanan input: **Tempel** (sekunder) dan **Cek Tautan** (utama).
- Aplikasi juga membaca clipboard saat jendela difokuskan (bisa dimatikan di Pengaturan) dan menampilkan toast kecil: "Tautan TikTok terdeteksi. Buka?"

**Aturan deteksi:**

| Pola tautan | Hasil |
|---|---|
| `instagram.com`, `instagr.am` | Sidebar berpindah ke Instagram, tampil UI Instagram |
| `tiktok.com`, `vm.tiktok.com`, `vt.tiktok.com` | Sidebar berpindah ke TikTok, tampil UI TikTok |
| `x.com`, `twitter.com`, `t.co` | Sidebar berpindah ke X (Twitter), tampil UI X |
| `music.youtube.com` | Sidebar berpindah ke YouTube Music, tampil UI YouTube Music |
| `youtube.com`, `youtu.be` | Sidebar berpindah ke YouTube, tampil UI YouTube |
| Lainnya | Pesan galat: "Tautan ini belum didukung." |

Saat berpindah, tampilkan chip kecil di bawah input: `✓ Terdeteksi: TikTok` (latar biru buih, teks biru laut). Transisi: fade 150 ms, tanpa animasi berlebihan.

**Keadaan kolom tautan:** default (border abu), fokus (border biru laut 2 px), memuat (spinner kecil biru laut di dalam input), galat (border merah karang + pesan di bawah).

---

## 7. UI per Platform

Semua UI platform memakai pola yang sama agar konsisten: **Kolom Tautan → Kartu Pratinjau → Kartu Opsi → Tombol Unduh.** Yang berbeda hanya isi opsi.

### 7.1 Kartu Pratinjau (umum)
Kartu putih, border 1 px, radius 12 px, padding 16 px. Kiri: thumbnail 16:9 (lebar 280 px, radius 8 px). Kanan: judul (2 baris maks), nama pembuat, durasi, ikon platform kecil. Saat memuat: tampilkan skeleton abu muda.

### 7.2 Instagram
Header halaman: ikon Instagram + "Instagram". Subteks: "Postingan, Reel, dan Story publik."
- **Pratinjau:** thumbnail, nama akun, jenis (Postingan / Reel / Story / Carousel).
- **Opsi:**
  - Jenis unduhan: segmented control **Video** | **Foto** (muncul sesuai konten).
  - Carousel: grid thumbnail dengan kotak centang di tiap item, tombol "Pilih semua".
  - Kualitas: dropdown (Terbaik, Sedang, Hemat data).
- **Tombol utama:** "Unduh" (atau "Unduh 4 item" untuk carousel).

### 7.3 TikTok
Header: ikon TikTok + "TikTok".
- **Pratinjau:** thumbnail vertikal 9:16 (lebar 160 px) di kiri, judul, nama akun, durasi.
- **Opsi:**
  - Segmented control: **Video** | **Hanya Audio (MP3)**.
  - Toggle: "Tanpa watermark" (aktif default).
  - Kualitas: Terbaik, Sedang.
- **Tombol utama:** "Unduh".

### 7.4 X (Twitter)
Header: ikon X + "X (Twitter)".
- **Pratinjau:** thumbnail, nama akun, potongan teks cuitan (2 baris).
- **Opsi:**
  - Jenis: **Video** | **GIF** | **Foto** (sesuai konten).
  - Kualitas: daftar varian resolusi yang tersedia (misal 1080p, 720p, 480p).
- **Tombol utama:** "Unduh".

### 7.5 YouTube Music
Header: ikon not musik + "YouTube Music". Subteks: "Unduh lagu sebagai audio."
- **Pratinjau:** sampul album persegi 1:1 (120 px), judul lagu, artis, album, durasi.
- **Opsi:**
  - Format: **MP3** | **M4A** | **OPUS**.
  - Kualitas audio: 128 kbps, 192 kbps, 320 kbps.
  - Toggle: "Sertakan sampul dan info lagu" (aktif default).
- **Playlist:** jika tautan berupa playlist, tampil daftar lagu dengan kotak centang dan "Pilih semua".
- **Tombol utama:** "Unduh".

### 7.6 YouTube
Header: ikon YouTube + "YouTube".
- **Pratinjau:** thumbnail 16:9, judul, nama kanal, durasi.
- **Opsi:**
  - Jenis: segmented control **Video** | **Hanya Audio**.
  - Resolusi (video): dropdown 360p, 480p, 720p, 1080p, 1440p, 4K (hanya yang tersedia).
  - Format: **MP4** | **WEBM** (video), **MP3** | **M4A** (audio).
  - Toggle: "Unduh subtitle" (muncul jika tersedia).
- **Playlist:** daftar video dengan kotak centang dan "Pilih semua".
- **Tombol utama:** "Unduh".

### 7.7 Keadaan kosong (sebelum tautan ditempel)
Tengah area konten: ikon platform besar warna biru buih (96 px), judul "Tempel tautan Instagram" (sesuaikan platform), teks bantuan abu tinta: "Salin tautan dari aplikasi atau browser, lalu tempel di kolom di atas." Tidak ada ilustrasi rumit.

---

## 8. Antrean

Halaman daftar unduhan yang sedang berjalan dan menunggu.

- **Judul:** "Antrean" + keterangan "3 unduhan aktif".
- **Aksi di kanan judul:** tombol sekunder "Jeda Semua", tombol teks "Batalkan Semua".
- **Baris item** (tinggi 88 px, pemisah border 1 px):
  - Thumbnail 64 px (radius 8).
  - Judul (1 baris, terpotong …), ikon platform kecil + keterangan "TikTok · MP4 · 1080p".
  - Bar progres tipis (6 px) lebar penuh baris, dengan persentase, kecepatan, dan sisa waktu di bawahnya ("62% · 4,2 MB/dtk · 12 dtk lagi").
  - Kanan: tombol ikon **Jeda/Lanjut** dan **Batal**.
- **Status:** Mengunduh (biru laut), Menunggu (abu), Dijeda (kuning pasir), Gagal (merah karang, dengan tombol "Coba Lagi").
- **Kosong:** "Belum ada unduhan di antrean." + tombol "Tempel Tautan".

---

## 9. Riwayat

Catatan semua unduhan (berhasil maupun gagal).

- **Judul:** "Riwayat".
- **Toolbar:** kolom cari (lebar 320 px), filter dropdown "Semua platform", tombol teks "Hapus Riwayat".
- **Daftar dikelompokkan per tanggal:** "Hari ini", "Kemarin", "Minggu ini", dst.
- **Baris item:** thumbnail 48 px, judul, platform + format, ukuran file, jam, ikon status (✓ hijau karang atau ! merah karang). Aksi di kanan saat hover: "Unduh Ulang".
- **Kosong:** "Riwayat masih kosong."

---

## 10. Selesai

Hanya unduhan yang berhasil, siap dibuka.

- **Judul:** "Selesai" + keterangan jumlah dan total ukuran.
- **Tampilan:** daftar (default) dengan opsi grid thumbnail.
- **Baris item:** thumbnail, judul, platform · format · ukuran, waktu selesai.
- **Aksi per item:** tombol utama kecil "Buka", tombol sekunder "Tampilkan di Folder", menu "⋯" (Salin tautan asli, Hapus dari daftar).
- **Aksi atas:** "Buka Folder Unduhan".
- **Kosong:** "Belum ada unduhan selesai."

---

## 11. Pengaturan

Sedikit tetapi penting. Satu halaman, tanpa tab. Dikelompokkan dalam kartu putih dengan border tipis.

**Unduhan**
1. **Folder unduhan:** path ditampilkan + tombol "Ubah".
2. **Unduhan bersamaan:** stepper atau dropdown 1–5 (default 3).
3. **Kualitas bawaan:** dropdown (Terbaik, Sedang, Hemat data).

**Aplikasi**
4. **Deteksi tautan dari clipboard:** toggle (default aktif).
5. **Notifikasi saat selesai:** toggle (default aktif).

**Tentang** (teks kecil di dasar): "Nesia Downloader v1.0.0" dan tautan "Periksa pembaruan".

Tidak ada pengaturan tema, bahasa, atau proxy pada versi awal.

---

## 12. Komponen

| Komponen | Spesifikasi |
|---|---|
| Tombol utama | Tinggi 40 px, latar `#0A6C8F`, teks putih, radius 8. Hover `#08566F`, tekan `#064559`, nonaktif `#C9D6DD` |
| Tombol sekunder | Tinggi 40 px, latar putih, border `#E3EAF0`, teks `#0F1F2B`. Hover latar `#F2F9FC` |
| Tombol teks | Tanpa border, teks biru laut, hover garis bawah |
| Input | Tinggi 48 px (kolom tautan) atau 40 px (lainnya), border 1 px, fokus border biru laut 2 px |
| Dropdown | Gaya sama dengan input, panah chevron abu tinta |
| Segmented control | Latar `#F7FAFC`, radius 8, segmen aktif putih dengan border biru laut dan teks biru laut |
| Toggle | Mati: jalur abu `#C9D6DD`. Hidup: jalur biru laut, kenop putih |
| Kotak centang | 18 px, radius 4, tercentang biru laut dengan tanda putih |
| Chip | Tinggi 28 px, pil, latar biru buih, teks biru laut 12 px |
| Bar progres | Tinggi 6 px, radius 3 |
| Kartu | Putih, border 1 px, radius 12, padding 16–20 |
| Toast | Kanan bawah, putih, border, bayangan lembut, hilang otomatis 4 dtk |
| Dialog | Tengah layar, lebar 440 px, radius 12, latar belakang digelapkan `rgba(15,31,43,0.35)` |

---

## 13. Teks dan Nada Bahasa

- Ringkas, ramah, jelas. Hindari istilah teknis.
- Contoh: "Tempel tautan di sini…", "Tautan terdeteksi", "Unduh", "Coba Lagi", "Belum ada unduhan di antrean."
- Pesan galat menjelaskan penyebab dan solusi: "Tautan tidak dapat dibuka. Pastikan konten bersifat publik lalu coba lagi."

---

## 14. Daftar Layar untuk Stitch

Buat layar berikut (semua desktop Windows 1280 x 800):

1. Instagram — kosong
2. Instagram — tautan terdeteksi dengan pratinjau dan opsi
3. TikTok — tautan terdeteksi
4. X (Twitter) — tautan terdeteksi
5. YouTube Music — tautan terdeteksi
6. YouTube — tautan terdeteksi
7. Antrean (dengan 3 item aktif)
8. Riwayat
9. Selesai
10. Pengaturan

---

## 15. Yang Perlu Dihindari

- Warna merek platform yang ramai (pink, merah, hitam) di antarmuka.
- Mode gelap, gradasi tebal, bayangan berat, atau elemen 3D.
- Lebih dari satu warna aksen.
- Banyak pengaturan atau menu bersarang.
- Ilustrasi besar atau animasi mencolok.
- Teks kecil di bawah 12 px.
