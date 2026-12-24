# Huginn 2 — tasarım

**Neden:** 2022 TÜRKSAT Model Uydu yarışması için yazılan yer istasyonunu bugün yeniden çalışır ve
gösterilebilir hale getirmek. Uydu artık yok; uygulama bu yüzden kendi simüle uydusuyla gelir.

## Hedefler
- Tek Windows `.exe`, kurulum ve Office gerektirmez. Arayüz Türkçe, koyu, tek ekran.
- Eski 28 alanlı `*` ayrılmış paket ve tek karakterlik komutlar aynen korunur.
- Kaynaklar: simülasyon, seri port, kayıt tekrarı. Üçü de ham satır üretir ve aynı ayrıştırıcıdan geçer.
- Hiçbir hata sessizce yutulmaz: bozuk ve kayıp paketler sayılır, olay günlüğüne yazılır.
- Her uçuş otomatik CSV'ye kaydedilir; `.xlsx` dışa aktarılır; CSV tekrar oynatılır.
- Simülasyon: bekleme, yükselme, uydu inişi, ayrılma, görev yükü inişi (200 m'de 10 sn askıda), kurtarma.
  Duraklatma, hızlandırma, paket kaybı, GPS ve basınç arızası. Servo ve motor komutları uçuşu etkiler.

## Kapsam dışı
Gerçek kamera akışı ve eski gömülü web sayfaları; çoklu dil; veritabanı.

## Yaklaşımlar
1. **.NET + Avalonia (seçildi):** C# mirası sürer, seri port doğal, Linux'ta da çalıştırılıp denenebilir.
2. WinForms'u yamamak: en az iş, ama görünüm sınırlı ve terk edilmiş bağımlılıklar kalır.
3. Web: açması kolay, seri port ve masaüstü karakteri kaybolur.

## Paket (0–27)
takım, paket no, gün, ay, yıl, saat, dakika, saniye, basınç1, basınç2 (hPa), yükseklik1, yükseklik2 (m),
irtifa farkı (m), iniş hızı (m/s), sıcaklık (°C), pil (V), GPS1 enlem, boylam, irtifa, GPS2 enlem, boylam,
irtifa, statü, pitch, roll, yaw (°), dönüş sayısı, video bilgisi. 1 = görev yükü, 2 = taşıyıcı.

Komutlar: `!` servo kilitle, `@` servo aç, `%` motor aç, `&` motor kapat, `?` video.
(Eski kod `é` yazıyordu; SerialPort'un ASCII kodlaması bunu hatta `?` olarak gönderiyordu.)
