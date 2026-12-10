# Microsoft Store listesi

Partner Center → Postacı → Mağaza listeleri alanlarına kopyalanacak metinler. Alan sınırları parantez içinde.
Gizlilik ilkesi URL'si her iki dilde de aynı sayfaya gider; sayfa kendi içinde dil bağlantısı taşır.

## Ortak alanlar

| Alan | Değer |
|---|---|
| Gizlilik ilkesi URL'si | https://github.com/ordaolmayanadam/postaci/blob/main/PRIVACY.md |
| Web sitesi | https://github.com/ordaolmayanadam/postaci |
| Destek iletişimi | https://github.com/ordaolmayanadam/postaci/issues |
| Telif hakkı | Copyright (c) 2026 Postacı contributors · MIT License |
| Kategori | Verimlilik (Productivity) |

### Yaş derecelendirmesi (IARC anketi)

- Uygulama türü: oyun değil; iletişim / verimlilik uygulaması.
- Şiddet, cinsellik, kumar, uyuşturucu ve benzeri içerik: **hayır**.
- Kullanıcılar birbiriyle iletişim kuruyor mu ya da içerik paylaşıyor mu: **evet** (e-posta). Beklenen sonuç
  "3+ / Herkes" ve "Kullanıcılar Etkileşime Girer" (Users Interact) notu.
- Konum paylaşımı, uygulama içi satın alma, reklam: **hayır**.

### Kısıtlı yetenek: runFullTrust

Paketli her Win32 (WinUI 3 / Windows App SDK) uygulaması bu yeteneği ister; kaldırılamaz. Partner Center'daki
"Why do you need the runFullTrust capability" alanına:

```text
Postacı is a desktop (Win32) mail, calendar and contacts client for on-premises Exchange Server, built with WinUI 3 and the Windows App SDK on .NET. Like every packaged Win32 desktop app, it needs runFullTrust to run outside the AppContainer; it cannot run without it.

It uses full trust only for standard desktop features:
- Connecting over HTTPS to the user's own Exchange server (Exchange Web Services), including Windows integrated sign-in (Kerberos/NTLM) on domain-joined PCs.
- Storing the user's password in Windows Credential Manager (CredWrite/CredRead) instead of on disk.
- A notification-area (system tray) icon so the app can keep checking for new mail when its window is closed, and the declared startup task (off by default, enabled only by the user).
- Showing message bodies in Microsoft Edge WebView2, with scripts disabled.
- Toast notifications through the declared COM activator.

The app has no telemetry or analytics, contacts no server other than the Exchange server the user configures, does not modify system settings, and does not install drivers or services. The source code is public under the MIT license: https://github.com/ordaolmayanadam/postaci
```

### Ekran görüntüleri

- En az bir, en fazla on adet; 1366×768 ya da daha büyük (önerilen 1920×1080), PNG.
- Gerçek posta, kişi adı, adres ya da sunucu adı **görünmemeli**: deneme posta kutusu ve uydurma içerik kullanın.
- Önerilen sıra: posta (okuma bölmesi açık, açık tema) → konuşma görünümü → takvim haftalık görünüm → kişiler →
  koyu tema → ayarlar. Her iki dil için ayrı görüntü yüklenebilir; arayüz dilini Ayarlar → Görünüm → Dil'den seçin.

### Mağaza görselleri

`store/images/` altında; kaynakları `store/art/` (HTML), yeniden üretmek için `pwsh store/art/render.ps1`
(Microsoft Edge ile, ekran görüntüleri `store/screenshots/`'tan alınır).

| Partner Center alanı | Dosya | Boyut |
|---|---|---|
| 9:16 Poster art | `poster-9x16-tr.png` / `poster-9x16-en.png` | 1440×2160 |
| 1:1 Box art | `box-1x1.png` (iki dilde aynı) | 2160×2160 |
| 16:9 Super hero art | `hero-16x9-tr.png` / `hero-16x9-en.png` | 3840×2160 |

Super hero art ürün adını içeremez: üzerinde başlık yok, ekran görüntülerinin adı taşıyan başlık çubuğu kırpılır.
Store başlığı ve düğmeleri sol alta bindirdiği için pencereler sağ üstte durur.

---

## Türkçe (tr-TR)

**Ürün adı:** Postacı

**Kısa açıklama** (1000 karakter)

> Şirket içi Exchange Server için hızlı ve modern bir posta, takvim ve kişiler uygulaması. Exchange Web Services
> üzerinden bağlanır; telemetri yoktur ve yalnızca kendi sunucunuzla konuşur.

**Açıklama** (10.000 karakter)

> Postacı, kurum içinde barındırılan Exchange Server 2016, 2019 ve Subscription Edition posta kutuları için
> geliştirilmiş modern bir Windows istemcisidir. Posta, takvim ve kişilerinize Exchange Web Services (EWS) üzerinden,
> Windows'un kendi görünümüne uyan sade bir arayüzle ulaşırsınız.
>
> POSTA
> • Yeni postalar anında gelir; Windows bildirimi ve görev çubuğu rozetiyle haber verilir.
> • Konuşma görünümü, çoklu seçim ve klasörlere sürükle-bırak.
> • Sunucu taraflı arama, biçimli ileti yazma, taslaklar, ekler ve imza.
> • Toplantı davetlerini doğrudan iletiden kabul edin, belirsiz deyin ya da reddedin.
>
> TAKVİM
> • Gün ve hafta için saat ızgarası, ay için gündem listesi; etkinlikleri sürükle-bırak ile taşıma.
> • Toplantı oluşturma ve katılımcıların uygunluk durumunu görme.
>
> KİŞİLER
> • Kişisel kişileriniz ve şirket rehberi (genel adres listesi) tek yerde.
>
> GÜVENLİ VE GİZLİ
> • İleti içeriğinde betikler kapalı, uzak resimler varsayılan olarak engelli.
> • Parolanız yalnızca Windows Kimlik Bilgisi Yöneticisi'nde tutulur.
> • Etki alanındaki bilgisayarlarda Windows oturumunuzla parolasız bağlantı (Kerberos/NTLM).
> • Telemetri, reklam ya da analiz yoktur; uygulama yalnızca sizin Exchange sunucunuza bağlanır.
>
> WINDOWS'A UYUMLU
> • Açık ve koyu tema, Mica arka planı, sistem tepsisi ve Windows açılışında başlatma.
> • Türkçe ve İngilizce arayüz; tarih ve saat biçimleri seçilen dile uyar.
>
> Postacı açık kaynaklıdır (MIT lisansı) ve büyük ölçüde yapay zekâ desteğiyle geliştirilmiştir. Kaynak kodu, sorun
> bildirimi ve katkılar için: github.com/ordaolmayanadam/postaci
>
> Gereksinim: şirket içi Exchange Server 2016 ya da üstü ve EWS erişimi. Exchange Online (Microsoft 365) ve modern
> kimlik doğrulama (OAuth) desteklenmez.

**Bu sürümdeki yenilikler** (1500 karakter)

> Yeni:
> - Toplantı yanıtları ve iptalleri tanınıyor: kim kabul etti, kim reddetti bir bakışta görünür; iptal edilen
>   toplantı tek tıkla takvimden kaldırılır.
> - Silme ve taşımada soru yok, Geri al var (Ctrl+Z da çalışır); posta, kişiler ve takvimde aynı.
> - Renk setleri: vurgu, önem ve durum renklerini Ayarlar'dan seçin, düzenleyin, içe ve dışa aktarın.
> - Posta listesinde gün başlıkları (Bugün, Dün, Bu hafta…); yeni iletide emoji kutusu.
> - Kişi kartında otomatik yanıt, bugünkü müsaitlik ve dağıtım listesi üyeleri.
>
> İyileştirmeler:
> - Daha hızlı okuma: son okunan iletiler anında açılır, sonraki ve önceki ileti önceden getirilir.
> - Arama tüm klasörlerde, aranan sözcükler vurgulu; konuşmada eski iletiler katlanır.
> - Windows tasarım kılavuzlarına uyum: F6 ile bölmeler arasında geçiş, yüksek karşıtlık renkleri, Windows'un
>   animasyon ayarı.
> - Takvimde bugün ve hafta sonu belirgin, biten etkinlikler soluk; ayrıntı bölmesi yalnızca seçimde açılır.
> - Ağ değişince (VPN, Wi-Fi, uyku) kopan bağlantı hata göstermeden yeniden kurulur.
>
> Düzeltmeler:
> - Parola değişince eski parolayla yapılan yeniden denemeler hesabı kilitleyebiliyordu; artık reddedilen parola bir
>   daha denenmez.
> - Kapanan yeni ileti pencereleri bellekte kalıyordu.
> - Bazı iletilerde yeni posta bildirimi hiç gösterilmiyordu.
> - Bazı saat dilimlerinde katılımcı müsaitliği alınamıyordu.

**Ürün özellikleri** (en fazla 20, her biri 200 karakter)

- Şirket içi Exchange Server 2016, 2019 ve Subscription Edition desteği
- Anında yeni posta, Windows bildirimleri ve görev çubuğu rozeti
- Konuşma görünümü ve sunucu taraflı arama
- Takvim ızgarasında sürükle-bırak ve katılımcı uygunluğu
- Etkinlik anımsatıcıları ve tek tıkla toplantıya katılma (Teams, Zoom, Meet, Webex, Jitsi)
- Kişisel kişiler ve şirket rehberi
- Etki alanında Windows oturumuyla parolasız bağlantı
- Betiksiz okuma, uzak resimler varsayılan olarak engelli
- Telemetri yok, yalnızca kendi sunucunuzla bağlantı
- Açık ve koyu tema, Türkçe ve İngilizce arayüz

**Ek sistem gereksinimleri**

> Şirket içi Exchange Server 2016 ya da üstü, Exchange Web Services (EWS) erişimi. Windows 10'da Microsoft Edge
> WebView2 Runtime gerekir (Windows 11'de hazır gelir).

**Arama terimleri** (en fazla 7)

Exchange, e-posta, posta, takvim, EWS, Outlook alternatifi, kişiler

---

## English (en-US)

**Product name:** Postacı

**Short description** (1000 characters)

> A fast, modern mail, calendar and contacts app for on-premises Exchange Server. Connects through Exchange Web
> Services, has no telemetry and talks only to your own server.

**Description** (10,000 characters)

> Postacı is a modern Windows client for mailboxes hosted on on-premises Exchange Server 2016, 2019 and Subscription
> Edition. Reach your mail, calendar and contacts through Exchange Web Services (EWS) in a clean interface that fits
> right into Windows.
>
> MAIL
> • New mail arrives instantly, announced by Windows notifications and a taskbar badge.
> • Conversation view, multi-select and drag-to-folder.
> • Server-side search, rich-text compose, drafts, attachments and signatures.
> • Accept, tentatively accept or decline meeting invitations right from the message.
>
> CALENDAR
> • Day and week time grids and a month agenda; drag events to reschedule.
> • Create meetings and see attendee availability.
>
> CONTACTS
> • Your personal contacts and the company directory (Global Address List) in one place.
>
> SAFE AND PRIVATE
> • Scripts are disabled in messages and remote images are blocked by default.
> • Your password is kept only in Windows Credential Manager.
> • Password-less connection with your Windows session on domain-joined PCs (Kerberos/NTLM).
> • No telemetry, ads or analytics; the app connects only to your Exchange server.
>
> MADE FOR WINDOWS
> • Light and dark themes, Mica backdrop, system tray and start with Windows.
> • English and Turkish interface; date and time formats follow the chosen language.
>
> Postacı is open source (MIT license) and was largely developed with the help of AI. Source code, issues and
> contributions: github.com/ordaolmayanadam/postaci
>
> Requires on-premises Exchange Server 2016 or later with EWS access. Exchange Online (Microsoft 365) and modern
> authentication (OAuth) are not supported.

**What's new in this version** (1500 characters)

> New:
> - Meeting responses and cancellations are recognized: see at a glance who accepted or declined, and remove a
>   cancelled meeting from your calendar in one click.
> - No question when deleting or moving, but Undo (Ctrl+Z works too), alike in mail, contacts and calendar.
> - Color sets: pick, edit, import and export the accent, importance and status colors in Settings.
> - Day headings in the mail list (Today, Yesterday, This week…); an emoji picker in new messages.
> - The person card shows automatic replies, today's availability and distribution list members.
>
> Improvements:
> - Faster reading: recently read messages open instantly, and the next and previous messages are fetched ahead.
> - Search across all folders with the searched words highlighted; older messages fold away in conversations.
> - Follows the Windows design guidelines: F6 moves between panes, high contrast colors, Windows' animation setting.
> - The calendar sets off today and the weekend and dims past events; the detail pane opens only on a selection.
> - A connection dropped by a network change (VPN, Wi-Fi, sleep) is made again without an error.
>
> Fixes:
> - After a password change, retries with the old password could lock the account; a refused password is no longer
>   tried again.
> - Closed new message windows stayed in memory.
> - For some messages the new mail notification never appeared.
> - In some time zones attendee availability could not be fetched.

**Product features** (up to 20, 200 characters each)

- Supports on-premises Exchange Server 2016, 2019 and Subscription Edition
- Instant new mail, Windows notifications and taskbar badge
- Conversation view and server-side search
- Drag-and-drop calendar grid with attendee availability
- Event reminders and one-click meeting join (Teams, Zoom, Meet, Webex, Jitsi)
- Personal contacts and the company directory
- Password-less sign-in with your Windows session on domain-joined PCs
- Script-free reading, remote images blocked by default
- No telemetry; connects only to your own server
- Light and dark themes, English and Turkish interface

**Additional system requirements**

> On-premises Exchange Server 2016 or later with Exchange Web Services (EWS) access. On Windows 10, the Microsoft Edge
> WebView2 Runtime is required (it ships with Windows 11).

**Search terms** (up to 7)

Exchange, email, mail, calendar, EWS, Outlook alternative, contacts
