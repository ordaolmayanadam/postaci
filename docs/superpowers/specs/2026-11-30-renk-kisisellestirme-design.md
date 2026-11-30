# Renk setleri: kişiselleştirme (tasarım)

Önceki adım: [renk paleti, tutarlılık](2026-11-30-renk-paleti-design.md). Renkler artık tek bir JSON setinden ve Windows tema renklerinden geliyor. Bu adımda kullanıcı seti seçer, düzenler, içe ve dışa aktarır.

## Amaç

Terminal uygulamalarındaki gibi:

- kullanıcı hazır bir renk seti seçebilir;
- renkleri tek tek değiştirebilir;
- seti JSON dosyası olarak paylaşabilir.

Vurgu rengi de setten gelebilir.

## Hedefler, hedef dışı, kaçınılacaklar

**Hedefler**

- Ayarlar > Görünüm'de "Renk seti" bölümü:
  - set seçimi;
  - örnek şerit;
  - 9 renk, her biri açık ve koyu tema için;
  - renk seçici ve okunabilirlik notu;
  - içe aktar, dışa aktar, sil.
- İki hazır set: "Windows" (bugünkü renkler) ve "Postacı mavisi".
- Değişiklik uygulamaya **hemen** yansır, vurgu rengi dahil (kullanıcının kararı).

**Hedef dışı**

- Windows kontrollerinin vurgu dışındaki renklerini değiştirmek: yazı, kenarlık, zemin, düğme.
- Set adını uygulama içinde değiştirmek. Ad, JSON dosyasında değiştirilir.
- Yazı tipi ya da boyut gibi renk dışı tema özellikleri.
- Setlerin hesaplar ya da bilgisayarlar arasında eşitlenmesi.

**Kaçınılacaklar**

- Yüksek karşıtlık temasında setin herhangi bir rengi görünmesi. Orada her zaman sistem renkleri kullanılır.
- İleti HTML'inin kendi renklerine dokunmak. Yalnızca rengi olmayan iletilerin koyu zemini setten gelir, bugün olduğu gibi.
- Bozuk ya da kötü niyetli bir set dosyasının uygulamayı açılmaz hale getirmesi.

## Yaklaşımlar

**Düzenleyicinin yeri (kullanıcının seçimi: A)**

| | Yaklaşım | Değerlendirme |
|---|---|---|
| A | Ayarlar içinde açılır bölüm (SettingsExpander), yazı tipleri bölümü gibi | **Seçildi.** Ayarlar'ın geri kalanıyla aynı; değişiklik anında görülür. |
| B | Ayarlar'da seçim ve "Düzenle"; ayrı pencerede açık ve koyu önizleme, "Kaydet" ile uygulanır | Daha çok yer var ama bir adım fazla ve Ayarlar'ın diğer bölümlerinden farklı çalışır. |

**Vurgu renginin uygulanması (kullanıcının seçimi: hemen)**

| | Yaklaşım | Değerlendirme |
|---|---|---|
| 1 | Hemen uygula | **Seçildi.** Setin vurgu tonları uygulama kaynaklarına yazılır; WinUI'nin zaten oluşturduğu vurgu fırçaları yerinde yeniden renklendirilir: eski vurgu tonlarından birinde olan her opak fırça yeni tona geçer. Resmî bir yol değil (kullanıcı onayladı). Önce denenen tema yenilemesi fırçaları yenilemedi, kontrol kaynaklarını değiştirmek de WinUI'yi çökertti; ikisi de ölçümle görüldü. |
| 2 | Yeniden başlatınca uygula | Temiz ama renk seçerken sonuç görülmez. |

## Renkler ve JSON biçimi

Her renk açık ve koyu tema için ayrı verilir. Yalnızca `#RRGGBB` biçimi kabul edilir.

| Anahtar | Ne boyar | "Windows" açık / koyu |
|---|---|---|
| `accent` | Vurgu: düğmeler, anahtarlar, seçim, okunmamış işareti, takvimde bugün | *yok* (Windows vurgusu) |
| `statusBusy` | Meşgul | #0F6CBD / #0F6CBD |
| `statusTentative` | Belirsiz | #C19C00 / #C19C00 |
| `statusAway` | Ofis dışı | #8764B8 / #8764B8 |
| `statusFree` | Müsait (başka yerde, bilgi yok) | #8A8A8A / #8A8A8A |
| `statusCancelled` | İptal | #C42B1C / #C42B1C |
| `importance` | Yüksek önem işareti (ileti listesi ve okuma bölmesi) | #C42B1C / #FF99A4 |
| `nowLine` | Takvimde şimdi çizgisi | #C42B1C / #FF99A4 |
| `messageBackground` | Rengi olmayan iletilerin ve düzenleyicinin zemini | #FFFFFF / #2C2C2C |

- **`importance` ve `nowLine` için "Windows" değerleri:** WinUI'nin `SystemFillColorCritical` değerleridir. Bugünkü görünüm değişmez.
- **`accent`:** İsteğe bağlıdır. Yoksa ya da `null` ise Windows vurgusu kullanılır ve Windows'ta değişince uygulama da onu izler. Açık ve koyu değerlerden yalnızca biri verilmişse diğeri de Windows vurgusundan gelir.
- **Eski biçimdeki setler:** Önceki adımın setlerinde `importance` ve `nowLine` yoktur. Bu anahtarlar varsayılan setten alınır. Bilinmeyen anahtarlar yine yok sayılır.

### Postacı mavisi

Logodaki mavi; diğer renkler Windows setiyle aynı.

| Anahtar | Açık | Koyu |
|---|---|---|
| `accent` | #0D60B2 | #6CB8F6 |
| `statusBusy` | #1A7ACF | #1A7ACF |

## Vurgu tonları

WinUI tek bir vurgu değil, yedi ton kullanır:

- `SystemAccentColor`
- `Light1`, `Light2`, `Light3`
- `Dark1`, `Dark2`, `Dark3`

Açık tema görünen dolgu için `Dark1`'i, koyu tema `Light2`'yi kullanır. Bu yüzden:

- **Açık tema:** `light.accent` → `SystemAccentColorDark1`. `Dark2` ve `Dark3` ondan koyulaştırılarak türetilir. `SystemAccentColor` ondan biraz açılarak türetilir.
- **Koyu tema:** `dark.accent` → `SystemAccentColorLight2`. `Light1` biraz koyulaştırılarak, `Light3` açılarak türetilir.

Böylece kullanıcının seçtiği renk, düğmede gördüğü renk olur.

Türetme adımları uygulayıcının kararıdır, ama birim testle sabitlenir: sonuçlar sıralı olmalı ve seçilen renk aynen korunmalı. `accent` yoksa kaynaklardaki geçersiz kılmalar kaldırılır ve Windows vurgusu geri gelir.

## Uygulamaya yansıtma

**Ortak kaynak:** "Geçerli set" (`ColorSet` deposundan) tek yerdedir. Değiştiğinde bir olay yayınlanır.

| Renk | Nasıl uygulanır |
|---|---|
| Durum renkleri | Kodla çizilen görünümler (`Palette`) geçerli setten alır; olay gelince yeniden çizilir. |
| `importance`, `nowLine` | Tema sözlüklerindeki kendi fırçalarımız (`ImportanceBrush`, `NowLineBrush`). Default/Light sözlüklerinde fırça nesnesinin `Color`'ı yerinde değiştirilir; bağlı öğeler kendiliğinden güncellenir. HighContrast sözlüğü sistem rengini kullanır. XAML'de `SystemFillColorCriticalBrush` kullanan önem simgeleri ve şimdi çizgisi stili bu fırçalara geçer. |
| `messageBackground` | `MailFormat.DarkPageBackground` ve `DarkMessageColors` geçerli seti okur; şu an `DarkMessageColors` bunu açılışta bir kez önbelleğe alıyor, bu değişir. Açık WebView'ler olay gelince zeminlerini yeniler. |
| `accent` | Uygulama kaynaklarına yazılır ya da oradan kaldırılır; oluşmuş vurgu fırçaları yerinde yeniden renklendirilir. Yüksek karşıtlıkta vurgu yazılmaz. |

**Açılış:** Set, ilk pencere oluşmadan önce uygulanır. Böylece açılışta yenilemeye gerek kalmaz.

**Renk seçici:**

- Sürüklerken yalnızca bölümdeki örnek şerit ve renk kutusu anında değişir.
- Uygulamanın geneli seçici kısa bir süre durunca (yaklaşık 300 ms) ve seçici kapanınca güncellenir. Böylece vurgu yenilemesi her fare hareketinde yapılmaz.

## Ayarlar bölümü

Görsel öneri A'daki gibi, "Tema" kartının hemen altında.

**Başlık**

- "Renk seti", açıklama "Vurgu, takvim durumları ve ileti zemini".
- Sağda bir açılır kutu: önce hazır setler, sonra kullanıcının setleri, ada göre sıralı.

**İçerik**

- **Örnek şerit:** vurgu renginde bir düğme, üç durum etiketi, önem simgesi ve koyu zemin örneği.
- **Renk satırları:** 9 satır, her satırda "Açık" ve "Koyu" kutusu.
  - Kutuya tıklayınca bir Flyout içinde `ColorPicker` açılır: saydamlık yok, onaltılık giriş açık.
  - Vurgu satırında "Windows vurgusunu kullan" seçeneği de var.
- **Düğmeler:**
  - İçe aktar…
  - Dışa aktar…
  - Sil: yalnızca kullanıcının setinde görünür ve onay ister.

  Görseldeki "Varsayılana dön" düğmesi yerine "Sil" kondu. Hazır setler zaten değişmediği için "varsayılan" her zaman listede seçilebilir.

**Okunabilirlik notu:** Seçicinin altında görünür. Seçimi engellemez.

| Renk | Neye karşı | Eşik |
|---|---|---|
| `accent` açık | beyaz yazı | 4,5 : 1 |
| `accent` koyu | siyah yazı | 4,5 : 1 |
| `messageBackground` açık | siyah yazı | 4,5 : 1 |
| `messageBackground` koyu | beyaz yazı | 4,5 : 1 |
| `importance` ve `nowLine` | temanın sayfa zemini (açık #F3F3F3, koyu #202020) | 3 : 1 |

- Eşik geçilirse yeşil not ("Beyaz yazıyla okunur, 6,3 : 1"), geçilmezse sarı uyarı çıkar.
- Durum renklerine not konmaz. Takvimde bunlar hafif bir dolgu ve kenar çizgisi olarak çizilir, üstlerindeki yazı temanın yazı rengidir.
- Kontrast hesabı WCAG göreli parlaklık formülüyle ViewModels'te yapılır ve testlerle sınanır.

**Yüksek karşıtlık açıkken:** Bölüm görünür ama bir not, setin yüksek karşıtlıkta kullanılmadığını söyler.

## Setlerin saklanması

- **Hazır setler:** ViewModels'e gömülü JSON dosyaları, değişmez.
  - `Theming/Windows.json` (mevcut)
  - `Theming/PostaciMavisi.json`
- **Kullanıcının setleri:** Paketin yerel klasöründe `ColorSets\*.json`, her set bir dosya.
  - Dosya adı set adından türetilir: geçersiz karakterler `_` olur.
  - Okunamayan dosya listede görünmez, günlüğe yazılır ve uygulama açılmaya devam eder.
- **Seçili set:** `preferences.json`'da `colorSet` (set adı). Boş ya da bulunamayan bir ad "Windows" demektir.
- **Hazır bir seti düzenlemek:** İlk değişiklikte "<ad> (özel)" adlı bir kopya oluşur, seçili set o olur ve değişiklik ona yazılır. Ad doluysa "(özel 2)" gibi numaralanır.
- **Kullanıcının setini düzenlemek:** Değişiklik doğrudan o dosyaya yazılır, seçici kapanınca.
- **İçe aktarma:**
  - Kullanıcı bir `.json` seçer. 64 KB'tan büyük dosyalar reddedilir.
  - Okunan setin adı 60 karakterle sınırlanır, denetim karakterleri atılır.
  - Ad bir hazır sete ya da mevcut bir sete eşitse "(2)" eklenir.
  - Set kaydedilir ve seçilir.
  - Hata olursa Ayarlar'da bir InfoBar, hangi anahtarın hatalı olduğunu söyler, örneğin "dark.statusBusy". Mesaj Türkçe ve İngilizce yerelleştirilir.
- **Dışa aktarma:** Seçili set, hazır set de olabilir. Önerilen dosya adı "<ad>.json".
  - Yazılan JSON'da bütün anahtarlar bulunur, `accent` yoksa `null` olarak.
  - Set yalnızca ad ve renk içerir. Hesap, sunucu ya da kişi bilgisi yoktur.

## Kurala uyulacak teknik noktalar (önceki adımdan)

- Kodla çizilen öğeler rengi ya `ThemeResource` içeren uygulama stillerinden ya da öğenin kendi temasına göre geçerli setten alır.
- Koddan doğrudan alınan tema fırçası Windows temasını izler, bu yüzden kullanılmaz.
- ViewModel'ler renk vermez.

## Doğrulama

**Testler (ViewModels)**

- Yeni anahtarların okunması, eski setlere varsayılandan doldurulması.
- `accent`: yok, `null`, tek tema, geçersiz.
- Yazılan JSON'un yeniden okunduğunda aynı seti vermesi.
- Kontrast hesabı (bilinen değer çiftleri).
- Vurgu tonlarının türetilmesi: seçilen ton korunur, tonlar sıralıdır.
- Ad temizleme ve çakışan adların numaralanması.
- Büyük dosyanın reddi.
- Setlerin bir klasörden okunması: bozuk dosya atlanır.

**Demo (`--demo`, UI Automation ile)**

- Açık ve koyu temada set değiştirme: düğme vurgusu, takvim, önem simgesi, ileti zemini.
- Renk seçiciyle bir renk değiştirme.
- İçe ve dışa aktarma.
- Bir yeni ileti penceresi açıkken vurgu değiştirme.

**Yüksek karşıtlık:** Kullanıcı isterse denenir. Sistem ayarı değiştirilmez.

## Uygulayıcıya kalanlar

- Vurgu tonu türetmenin tam adımları (yukarıdaki test kurallarına uyarak).
- Bölümdeki düzenin ayrıntıları (boşluklar, simgeler), görseldeki A'ya yakın.
- Gecikme süresinin tam değeri.
- Hata mesajlarının tam metni.
