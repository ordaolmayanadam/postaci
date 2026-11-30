# Postacı geliştirme incelemesi (Kasım 2026)

Tartışma için hazırlandı. Konular: arayüzde renk tutarlılığı, Exchange dışı posta türleri, birden çok hesap,
eksik genel özellikler ve başka istemcilerde nadir bulunan, fark yaratacak özellikler. Hiçbiri gizlilik sözünü
("veriler yalnızca yapılandırdığınız sunucu ile bilgisayarınız arasında") geriletmeyecek biçimde önerildi;
geriletebilecek noktalar ayrıca işaretlendi.

## Kısaca önerilen sıra

1. **Renk paleti:** Küçük iş, hemen görünür; erişilebilirlik açığını da kapatır.
2. **Küçük ama büyük kazançlar:** Gönderimi geri al, yazdır, takip bayrakları, hızlı süzgeçler.
3. **Alıcı uyarıları:** Otomatik yanıt, büyük liste, dış alıcı. Kişi kartında kurduğumuz altyapı hazır.
4. **Birden çok Exchange hesabı ve paylaşılan posta kutuları.**
5. **Exchange dışı posta:** Önce arka uç arayüzü (davranış değişmeden), sonra IMAP/SMTP.
6. **Microsoft 365 (Graph) ve Gmail (OAuth):** Talep olursa.

---

## 1. Renk tutarlılığı

### Bulgular

| Konu | Nerede | Sorun |
|---|---|---|
| İki ayrı "vurgu" kaynağı | Düğmeler, gezinti, okunmamış nokta ve sayı, bağlantılar Windows vurgu rengini kullanıyor. Takvimde meşgul, bugün başlığı ve sütunu, uygunluk önerisi sabit Outlook mavisi `#0F6CBD`. | Vurgu rengi mavi değilse iki renk yan yana duruyor. Örneğin vurgu koyu gri-maviyse "Yeni etkinlik" düğmesi gri-mavi, "Bugün" başlığı parlak mavi. |
| Okunmamış işareti vurguya bağlı | `MailPage.xaml` (nokta, klasör sayısı) | Koyu ya da gri vurgu renklerinde okunmamış nokta ve sayı düz yazıdan ayırt edilmiyor. |
| Durum renkleri iki yerde kopya | `CalendarViewModel.StatusColor`, `AvailabilityView.StatusColor` | Aynı anlam iki ayrı tabloda; biri değişirse öbürü kayar. Renk ViewModel'de metin (hex) olarak duruyor. |
| Sabit yarı saydam griler | `WeekGridView` çizgileri, `AvailabilityView` izi, `HtmlEditor` ayırıcısı | Başka yerler temanın kenarlık fırçalarını (`CardStroke`, `DividerStroke`) kullanıyor; tonlar tutmuyor. |
| Kırmızılar farklı | "Şimdi" çizgisi sabit `#C42B1C`, önem simgesi `SystemFillColorCriticalBrush` | Koyu temada iki ayrı kırmızı. |
| İleti zemini sabit | Koyu temada `MailFormat.DarkPageBackground = #38353C` | Okuma bölmesi ve yeni ileti metin alanı, pencere katmanlarından farklı tonda. |
| Yüksek karşıtlık | Kodda sabit renk kullanılan her yer | Windows yüksek karşıtlık temalarında sabit renkler sistem renklerine uymuyor. Bu bir erişilebilirlik açığı. |

### Öneri

- **Tek palet:** `Themes/Palette.xaml` adında tek bir renk sözlüğü. İçinde Light, Dark ve HighContrast tema sözlükleri, anlamsal adlarla:
  - `Status.Busy`, `Status.Tentative`, `Status.Away`, `Status.Free`, `Status.Cancelled`
  - `Calendar.Today`, `Calendar.Now`, `Grid.Line`, `Mail.Unread`
- **Renkler görünüme taşınsın:** ViewModel'ler renk değil durum (enum) versin, renge görünüm karar versin.
- **Senin kararın, vurgu politikası:**
  - (a) Her yerde Windows vurgusu
  - (b) Her yerde Postacı mavisi
  - (c) Ayarlardan seçilebilsin: "Uygulama rengi: Windows / Postacı mavisi"

  Önerim (c), varsayılan Windows. Okunmamış ve bugün gibi anlam taşıyan işaretler, vurgu çok koyu ya da griyse okunur bir tona düşsün.
- **İş büyüklüğü:** Küçük-orta, bir iki oturum.

---

## 2. Exchange dışı posta türleri

### Bugünkü durum

- Tek arka uç var: `ExchangeMail.Core/Ews` altında yaklaşık 1.900 satırlık `EwsClient`.
- ViewModel'ler istemciyi doğrudan çağırıyor: yaklaşık 120 çağrı. En çok `MainViewModel`, `CalendarViewModel` ve `ComposeViewModel` kullanıyor.
- Giriş ekranı yalnızca EWS adresini ve Autodiscover'ı biliyor.

### Seçenekler

| Tür | Ne sağlar | Kitaplık | Zorluk | Not |
|---|---|---|---|---|
| **IMAP + SMTP** | Posta (Gmail, iCloud, Yahoo, Fastmail, şirket sunucuları) | MailKit (MIT) | Orta-büyük | IDLE ile anlık posta. Sunucuda konuşma görünümü ve zengin arama yok; bunlar istemcide yapılır. |
| CalDAV / CardDAV | Takvim ve kişiler (IMAP hesapları için) | .NET'te olgun kitaplık az | Büyük | İkinci aşama. |
| POP3 | Yalnızca indirme | MailKit | Küçük | Eski; önermiyorum. |
| **Microsoft 365 / Exchange Online** | Posta, takvim, kişiler | Microsoft Graph SDK | Büyük | EWS, Exchange Online'da 1 Ekim 2026'dan beri kademeli kapatılıyor, 1 Nisan 2027'de tamamen kapanacak; şirket içi Exchange'de EWS sürüyor. Entra uygulama kaydı gerekir, bazı kiracılarda yönetici onayı da. |
| **Gmail (OAuth)** | Posta | MailKit + Google OAuth | Orta (kod), ağır (süreç) | IMAP için gereken `mail.google.com` kapsamı "kısıtlı": Google doğrulaması gerekir, büyük olasılıkla yıllık ücretli CASA güvenlik değerlendirmesiyle birlikte (100+ kullanıcıda). İki adımlı doğrulamalı hesaplarda uygulama parolasıyla IMAP bugün de çalışır. |

### Gizlilik açısından

- **Sağlayıcıyla konuşmak sözle uyumlu:** Kullanıcının kendi seçtiği posta sağlayıcısıyla konuşmak, "yalnızca sizin sunucunuz" sözüyle uyumlu. Gizlilik metni ve Store beyanı çoğul olacak şekilde güncellenir ("yapılandırdığınız posta sunucuları").
- **Dikkat, önbellek:** IMAP'te hız için genelde yerel önbellek tutulur. Gizlilik ilkesi ise bugün "uygulama kalıcı bir kopya tutmaz" diyor. Önerim önbelleksiz başlamak, yalnızca bellekte tutmak. Önbellek gerekirse ayrı karar olsun; şifreli (DPAPI), isteğe bağlı ve ilkede açıkça yazılı olmalı.

### Mimari öneri

1. **Arka uç arayüzleri:** Core'da `IMailBackend`, `ICalendarBackend`, `IContactsBackend`, `IDirectoryBackend` ve yetenek bayrakları (rehber, uygunluk, MailTips, konuşmalar, sunucu araması). İlk uygulama EWS olur ve davranış değişmez. Mevcut testler bu adımı güvenceye alır.
2. **Yeteneğe göre görünüm:** Exchange'e özgü özellikler (kişi kartında kuruluş şeması, rehber, otomatik yanıt, uygunluk, toplantı yanıtı) yeteneğe göre gizlenir.
3. **IMAP/SMTP:** Posta için.
4. **Graph ve Gmail:** Talebe göre.

---

## 3. Birden çok hesap

### Bugünkü durum

- **Hesap ayarı:** `settings.json` tek hesap tutuyor (`AccountSettings`).
- **Parolalar:** Credential Manager'da kullanıcı adına göre saklanıyor; bu kısım çoklu hesaba hazır.
- **Tercihler:** Tek ve genel (`App.Preferences`).
- **Kabuk:** `ShellPage` tek bir `MailSession` ile anlık bildirim izleyicisini, anımsatıcıyı ve yoklama zamanlayıcısını kuruyor.
- **Bildirim ve tepsi:** Tek hesap varsayıyor.

### Gerekenler

- **Hesap listesi:** Ayar dosyası bir hesap listesine dönüşür; eski `settings.json` otomatik taşınır.
- **Hesap başına çalışanlar:** Her hesabın kendi oturumu, izleyicisi ve anımsatıcısı olur.
- **Hesap seçici:** Klasör bölmesinin üstüne gelir. Son turda eklediğimiz fotoğraflı hesap başlığı buna dönüşür.
- **Yeni iletide "Kimden" seçimi;** hesap başına imza.
- **Bildirimler:** Hangi hesaba geldiği yazar; bildirime tıklayınca o hesap açılır.
- **Birleşik Gelen Kutusu:** İsteğe bağlı, sonraki aşamada.

### Kurumsal kazanç: paylaşılan posta kutuları ve temsilci erişimi

Şirket içi Exchange kullanıcılarında çok istenen bir özellik: ortak bir destek kutusu ya da müdürün takvimi gibi. EWS bunu aynı oturumla yapabiliyor (posta kutusunu belirterek klasör açma). Arayüzü çoklu hesapla ortak olduğu için birlikte yapılmalı.

**Sıra:** Önce birden çok Exchange hesabı ve paylaşılan posta kutuları. IMAP gelince karışık hesaplar. Birleşik gelen kutusu en son. **İş büyüklüğü:** Orta.

---

## 4. Eksik genel özellikler (öteki istemcilerde standart)

| Özellik | Exchange desteği | Öncelik | Not |
|---|---|---|---|
| Gönderimi geri al (5–10 sn) | Yerel gecikme | Yüksek | Kolay; büyük güven hissi. |
| Yazdır | WebView2 yazdırma | Yüksek | Kolay. |
| Takip bayrakları (bayrakla, tamamlandı, son tarih) | `Flag` | Yüksek | Listede bayrak, "Bayraklı" süzgeci. |
| Hızlı süzgeçler: okunmamış, bayraklı, bana gelen, ekli | FindItem kısıtları | Yüksek | Liste başlığında küçük düğmeler. |
| Kategoriler (renkli etiketler) | `Categories`, ana liste | Orta | Renk paletine bağlanır. |
| Daha sonra gönder | Ertelenmiş gönderim özelliği | Orta | Sunucu tarafında; uygulama kapalıyken de gider. |
| Gereksiz olarak işaretle, göndereni engelle | `MarkAsJunk` | Orta | |
| Gelen kutusu kuralları | `GetInboxRules` / `UpdateInboxRules` | Orta | Ayarlarda basit bir kural düzenleyici. |
| Şablonlar ve hazır metinler | Yerel ya da taslak klasörü | Orta | |
| Abonelikten çık | `List-Unsubscribe` başlığı | Düşük-orta | Bağlantı dış siteye gider; yalnızca kullanıcı tıklayınca, onayla. |
| Okundu bilgisi isteği | İleti özelliği | Düşük | |
| Görevler (To Do) | EWS Tasks | Düşük | Büyük iş. |
| S/MIME imzalı ve şifreli posta | Sertifika işlemleri | Düşük (kurumsal talep olursa yüksek) | Büyük iş. |

Not: Tek tuşla arşivlemeyi daha önce "olmasın" dedin, listeye koymadım.

---

## 5. Fark yaratacak özellikler (başka istemcilerde nadir)

Hepsinde veri bilgisayarda ya da kendi sunucunda kalır.

1. **Alıcı ekleyince akıllı uyarılar (MailTips):**
   - "Ayşe 5 Aralık'a kadar izinde."
   - "Bu liste 312 kişiye gidecek."
   - "Şirket dışından 2 alıcı var."
   - "Alıcının posta kutusu dolu."

   Masaüstü Outlook'ta kısmen var, yeni Outlook'ta ve öteki istemcilerde zayıf. Otomatik yanıt ve dağıtım listesi altyapısı artık elimizde.
2. **"Eki unuttun mu?" ve yanıt-tümü koruması:**
   - Metinde "ekte" ya da "ekteki" geçiyor ama ek yoksa gönderirken sorar.
   - Büyük bir listeye yanıt-tümü yapılırken uyarır.
3. **Toplantı hazırlık kartı:** Anımsatıcı bildiriminden tek tıkla açılır. Katılımcıların bugünkü durumu, o toplantıyla ilgili son iletiler ve ekler bir arada.
4. **"Bugün kim ofiste?":** Sık yazıştığın kişilerin bugünkü durumu ve otomatik yanıtı, kişi listesinde küçük rozetler olarak. Uygunluk 100 kişiye kadar tek istekte sorulabiliyor.
5. **Ek gezgini:** Tüm ekler türe, kişiye ve tarihe göre tek ekranda. Exchange araması kullanılır, indirme yalnızca istenince yapılır.
6. **Cihaz üstü yapay zekâ (isteğe bağlı):** Copilot+ bilgisayarlarda Windows'un kendi modeliyle (Phi Silica) uzun iletiyi özetleme ya da yanıt taslağı. Veri bilgisayardan çıkmaz, bu yüzden gizlilik sözünü bozmaz. Desteklemeyen makinede hiç görünmez.
7. **Boş zamanını paylaş:** Takvimden "şu saatlerde müsaitim" metnini tek tıkla iletiye eklemek.
8. **Sessiz saatler:** Belirlenen saatlerde yalnızca seçili kişilerden gelen iletiler için bildirim.

---

## Kaynaklar

- Exchange Online'da EWS'nin kapatılması: [Exchange Team, "Exchange Online EWS, your time is almost up"](https://techcommunity.microsoft.com/blog/Exchange/exchange-online-ews-your-time-is-almost-up/4492361),
  [MC1227454](https://mc.merill.net/message/MC1227454),
  [EWSAllowedAppIDs duyurusu](https://techcommunity.microsoft.com/blog/exchange/introducing-ewsallowedappids-preparing-final-phase-ews-retirement/4529471)
- Gmail kısıtlı kapsam ve güvenlik değerlendirmesi: [Restricted scope verification](https://developers.google.com/identity/protocols/oauth2/production-readiness/restricted-scope-verification),
  [Google Cloud SSS](https://support.google.com/cloud/answer/13463817),
  [Security Assessment](https://support.google.com/cloud/answer/13465431)
