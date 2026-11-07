namespace NesiaDownloader.Models;

public enum DownloadStatus
{
    Waiting,     // Menunggu
    Downloading, // Mengunduh
    Paused,      // Dijeda
    Completed,   // Selesai
    Failed       // Gagal
}
