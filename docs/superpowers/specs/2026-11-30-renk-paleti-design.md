# Renk paleti: tutarlılık (kısa tasarım)

## Amaç

Arayüzdeki renkler tek yerden gelsin. Böylece:

- vurgu rengi her yerde aynı olur;
- yüksek karşıtlık temaları çalışır;
- sonraki kişiselleştirme adımı (renk setleri) aynı biçimi kullanır.

## Hedefler ve hedef dışı

**Hedefler**

- Sabit renklerin hepsi ya Windows tema renklerine ya da tek bir renk setine bağlanır. Renk seti bir JSON dosyasıdır.
- Açık, koyu ve yüksek karşıtlık temalarının hepsinde doğru görünür.

**Hedef dışı (sonraki adım: kişiselleştirme)**

- Set seçimi
- Renk seçici
- Kullanıcının JSON yüklemesi ve dışa aktarması
- "Postacı mavisi" seti
- Setten vurgu rengi

**Kaçınılacaklar**

- Windows kontrollerinin kendi renklerini (yazı, kenarlık, düğme) ezmek.
- İleti HTML'inin içindeki renklere dokunmak.

## Yaklaşımlar

| | Yaklaşım | Değerlendirme |
|---|---|---|
| A | Anlamsal renkler tek kaynakta, geri kalanı Windows tema renkleri | **Seçildi.** |
| B | C# içinde tek renk sınıfı | Yüksek karşıtlık ve tema değişimi elle ele alınmalı; kişiselleştirmede dağınık kalır. |
| C | Yalnızca sistem renkleri | Durum renklerinin sistemde karşılığı yok, iki kopya sorunu sürer. |

### Renk kaynağı: JSON (kullanıcının kararı)

- **Varsayılan "Windows" seti:** ViewModels'e gömülü bir JSON dosyası. İleride kullanıcının yükleyeceği setlerle aynı biçimdedir.
- **Neden JSON:**
  - Okuma ve doğrulama saf .NET kodudur, testlerle sınanır.
  - Kodla çizilen görünümler renkleri doğrudan bellekteki setten alır.
- **XAML'de kalanlar:**
  - stiller (bugün etiketi, çizgiler, şimdi çizgisi);
  - tema başına opaklıklar;
  - yüksek karşıtlık kuralı (Windows'un o anki sistem renkleri JSON'a yazılamaz).
- **Konuşmada söylenenden bir sapma:** Setteki değerler bu adımda XAML tema sözlüklerine yazılmaz. Durum renklerini yalnızca kodla çizilen görünümler kullanıyor, sözlüğe yazmak şimdilik gereksiz. Vurgu rengi kişiselleştirmede setten gelmeye başlayınca, değerleri açılışta sözlüklere yazan kod o adımda eklenir.

## JSON biçimi

```json
{
  "name": "Windows",
  "light": {
    "statusBusy": "#0F6CBD", "statusTentative": "#C19C00", "statusAway": "#8764B8",
    "statusFree": "#8A8A8A", "statusCancelled": "#C42B1C", "messageBackground": "#FFFFFF"
  },
  "dark": {
    "statusBusy": "#0F6CBD", "statusTentative": "#C19C00", "statusAway": "#8764B8",
    "statusFree": "#8A8A8A", "statusCancelled": "#C42B1C", "messageBackground": "#2C2C2C"
  }
}
```

- **Renk biçimi:** Yalnızca `#RRGGBB`.
- **Eksik anahtar:** Varsayılan setten alınır.
- **Bilinmeyen anahtar:** Yok sayılır. Böylece eski sürüm, yeni sürümün setini açabilir.
- **Geçersiz renk ya da bozuk JSON:** Hangi anahtarın hatalı olduğunu söyleyen bir hata verir.

## Kararlar (kullanıcının seçtikleri)

### Takvimde bugün (1C)

- **Gün başlığı:** Vurgu renginde dolgulu etiket, üstündeki yazı vurgu üstü metin rengi.
- **Bugünün sütunu:** Vurgu renginin çok hafif tonu.
- **Uygunluk görünümündeki öneri bandı:** Vurgu rengi.

### Diğerleri

- **Okunmamış işareti ve klasör sayısı (2A):** Windows vurgusu. Bugünkü hali, değişmez.
- **"Şimdi" çizgisi (3):** Sistemin kırmızısı (`SystemFillColorCritical`).
- **Koyu ileti zemini (4B):** `#2C2C2C`, setin `dark.messageBackground` değeri.
  - Okuma bölmesi, yeni ileti metin alanı ve koyu ileti renk uyarlaması bunu kullanır.

## Değişmeyen görünüm, yalnızca kaynak değişir

- **Durum renkleri:** Yukarıdaki JSON'daki değerler, bugünküyle aynı.
  - İki kopya (`CalendarViewModel`, `AvailabilityView`) kalkar.
  - Meşgul vurguya bağlanmaz.
  - Başka yerde ve bilgi yok durumları iki görünümde de müsait grisi olur. Önceden takvimde maviydi.
- **Izgara çizgileri, uygunluk izi, düzenleyici ayırıcısı:** `DividerStrokeColorDefault`.
- **Hafta sonu sütunu:** Temanın hafif nötr dolgusu.
- **ViewModel'ler renk vermez:** Durum türü (`StatusKind`) verir. Renge görünüm karar verir.

## Yüksek karşıtlık

- Renk seti kullanılmaz:
  - meşgul, belirsiz ve ofis dışı sistemin vurgu rengine düşer;
  - müsait ve iptal sistemin gri yazı rengine düşer.
- Bugün, şimdi çizgisi ve çizgiler sistem renklerini zaten kendileri izler.
- Yarı saydam tonlar kullanılmaz.

## Kurala uyulacak teknik nokta

Kodla çizilen öğeler rengi iki yoldan biriyle alır:

- `ThemeResource` içeren uygulama stilleriyle;
- ya da öğenin kendi temasına göre renk setinden.

Koddan doğrudan alınan tema fırçası Windows temasını izler, Postacı'nın tema ayarını izlemez. Tema değişince takvim yeniden çizilir.

## Doğrulama

- **Testler:** Durum eşlemesi, varsayılan setin değerleri, eksik, bilinmeyen ve hatalı anahtarlar, koyu zemin.
- **Demo:** Açık ve koyu temada takvim, posta ve uygunluk görünümü.
- **Yüksek karşıtlık:** Kullanıcı isterse denenir.
