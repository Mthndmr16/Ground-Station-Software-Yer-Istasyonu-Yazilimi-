# Huginn Yer İstasyonu

TÜRKSAT Model Uydu Yarışması için geliştirilen Huginn'in yer istasyonu yazılımı. Model uydudan gelen
telemetriyi canlı gösterir, kaydeder ve uyduya komut gönderir. Uydu yanınızda yoksa yerleşik simülasyon
baştan sona bir uçuşu canlandırır.

![Huginn yer istasyonu, görev yükü inişte](docs/images/ekran.png)

*English: ground station for the TÜRKSAT model satellite competition, with a built-in simulated flight.
C# / .NET 10 / Avalonia.*

## Çalıştırma

**[Huginn'i indirin (Windows, 64 bit)](https://github.com/Mthndmr16/Ground-Station-Software-Yer-Istasyonu-Yazilimi-/releases/latest/download/Huginn-win-x64.zip)**

Zip'i bir klasöre çıkarın, `Huginn.exe` dosyasını açın ve **Uçuşu başlat** deyin. .NET ya da Office kurmanız
gerekmez. Uygulama dijital olarak imzalı olmadığı için Windows ilk açılışta uyarı gösterebilir. Yenilikler
[sürümler sayfasında](https://github.com/Mthndmr16/Ground-Station-Software-Yer-Istasyonu-Yazilimi-/releases).

Kaynaktan ([.NET 10 SDK](https://dotnet.microsoft.com/download) gerekir):

```bash
dotnet run --project src/Huginn.App
```

Tek dosyalık Windows paketi:

```bash
dotnet publish src/Huginn.App -c Release -r win-x64 -o publish
```

## Neler yapar

- **Üç veri kaynağı:** simülasyon, seri port ve kaydedilmiş uçuş. Üçü de aynı ayrıştırıcıdan geçer.
- **Simülasyon:** yükselme, paraşütle iniş, 400 m'de ayrılma, rotorla iniş, 200 m'de 10 saniye askıda kalma
  ve kurtarma. Uçuşu duraklatabilir, 10 kata kadar hızlandırabilirsiniz. Paket kaybı, bozuk paket, GPS ve
  basınç sensörü arızası uçuş sırasında açılıp kapanır.
- **Üç boyutlu uydu:** duruş, ayrılma ve rotor telemetriye göre canlanır. Ekran kartı gerektirmez, yavaş
  bilgisayarda çözünürlüğünü kendisi düşürür.
- **Komutlar:** servo, motor ve video. Simüle uydu bunlara gerçekten uyar: servoyu kilitlerseniz ayrılma
  olmaz, motoru durdurursanız görev yükü hızla düşer.
- **Kayıt:** her uçuş `Belgeler/Huginn` klasörüne CSV olarak yazılır, yeniden oynatılabilir ve Excel'e aktarılır.
  Disk yazmayı reddederse satırlar bekletilir ve her pakette yeniden denenir. Bozuk satırlar ile paket numarası
  beklenmedik olanlar, ham halleriyle aynı addaki `-bozuk.txt` dosyasında saklanır.
- **Bağlantı uyarıları:** sinyal kesilirse ya da bağlandıktan sonra 5 saniye içinde geçerli paket gelmezse
  olası nedeniyle birlikte bildirilir.

Kamera paneli telemetriden üretilen bir canlandırmadır, gerçek video değildir. Harita karoları
OpenStreetMap'ten iner ve saklanır; internet yokken konum izi haritasız çizilir.

## Telemetri paketi

Satır sonuyla biten, `*` ile ayrılmış 28 alan. 1 numaralı ölçümler görev yüküne, 2 numaralılar taşıyıcıya aittir.

| Sıra | Alan |
|---|---|
| 0–1 | Takım no, paket no |
| 2–7 | Gün, ay, yıl, saat, dakika, saniye |
| 8–9 | Basınç 1, basınç 2 (hPa) |
| 10–12 | Yükseklik 1, yükseklik 2, irtifa farkı (m) |
| 13–15 | İniş hızı (m/s), sıcaklık (°C), pil gerilimi (V) |
| 16–18 | GPS 1 enlem, boylam, irtifa |
| 19–21 | GPS 2 enlem, boylam, irtifa |
| 22 | Uydu statüsü |
| 23–25 | Pitch, roll, yaw (°) |
| 26–27 | Dönüş sayısı, video aktarım bilgisi |

Aşama şeridi şu statüleri tanır: `BEKLEMEDE`, `YUKSELME`, `UYDU_INIS`, `AYRILMA`, `YUK_INIS`, `ASKIDA`, `KURTARMA`.
Başka bir değer olduğu gibi gösterilir. Kendi kodlarınızı `FlightPhase.cs` içine ekleyebilirsiniz.

| Komut | Karakter |
|---|---|
| Servoyu kilitle / aç | `!` / `@` |
| Motoru çalıştır / durdur | `%` / `&` |
| Videoyu gönder | `?` |

## Kod düzeni

- `src/Huginn.Core`: paket, oturum, simülatör, kaynaklar ve kayıt. Arayüzden bağımsızdır.
- `src/Huginn.App`: Avalonia arayüzü.
- `tests/Huginn.Tests`: `dotnet test` ile çalışır.

2022'deki özgün WinForms sürümü git geçmişinde duruyor: `git show 375bd88`.

## Lisans

Huginn [MIT lisansı](LICENSE) ile dağıtılır. Saira yazı tipi [SIL Open Font License](src/Huginn.App/Assets/Fonts/OFL.txt) ile dağıtılır.
