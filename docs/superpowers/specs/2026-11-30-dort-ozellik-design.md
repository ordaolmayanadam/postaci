# Alıcı uyarıları, ek hatırlatması, hazırlık kartı, sessiz saatler (tasarım)

## Amaç

Gönderilmeden önce hataları yakalamak (1, 2), toplantıya hazırlıklı girmek (3) ve mesai dışında rahatsız edilmemek (6). Bu dört özellik [inceleme raporundaki](../../inceleme-2026-11.md) "fark yaratacak" listesinden kullanıcı tarafından seçildi.

## Hedefler, hedef dışı, kaçınılacaklar

**Hedefler:** Aşağıda tanımlanan dört özellik. Hepsinin metni Türkçe ve İngilizce.

**Hedef dışı**

- Şirketin özel posta ipucu metni (CustomMailTip) dışında yeni sunucu ayarı okumak.
- Hazırlık kartında takvimden bağımsız ayrı bir ekran.
- Sessiz saatlerde Windows'un "Rahatsız etmeyin" ayarına dokunmak.
- Önemli kişi (VIP) listesi.

**Kaçınılacaklar**

- Uyarıların göndermeyi engellemesi. Hepsi bilgi verir ya da sorar, karar kullanıcının.
- Sunucu dışına veri göndermek. Her şey ya kullanıcının Exchange'inden gelir ya da yerelde hesaplanır.
- İleti içeriğini günlüğe yazmak.

## Yaklaşımlar ve kullanıcının seçimleri

- **Görünüm:** Kullanıcı önce/sonra görselindeki önerileri kabul etti.
- **Hazırlık kartının yeri:** Takvim ayrıntısında "Hazırlık" bölümü ve hatırlatma bildiriminde "Hazırlık" düğmesi (seçenek A). Posta sayfasında şerit (B) seçilmedi: ekranın sürekli bir yerini kaplar ve aynı bilgi iki yerde olur.
- **Yapı:** Kararlar ViewModels'te saf işlevler olarak yazılır ve testlerle sınanır:
  - hangi uyarı gösterilir;
  - ek kelimesi geçiyor mu;
  - şu an sessiz mi;
  - ilgili ileti sorgusu.

  EWS çağrıları Core'da, görünüm App'te.

## 1. Alıcı uyarıları (MailTips)

**Ne zaman sorulur**

- Yeni ileti penceresinde Kime, Bilgi ya da Gizli alanı değiştikten 800 ms sonra sorulur. Pencere açılırken alıcı varsa (yanıtlar) o an da sorulur.
- Yalnızca çözülmüş adresler gönderilir. Son yanıt, adres kümesine göre önbelleğe alınır; aynı küme yeniden sorulmaz.

**İstek:** Mevcut `GetMailTips` genişletilir:

- Gönderen olarak kullanıcının adresi.
- Bütün alıcılar tek istekte.
- İstenen ipuçları: OutOfOfficeMessage, MailboxFullStatus, CustomMailTip, ExternalMemberCount, TotalMemberCount, MaxMessageSize, DeliveryRestriction, ModerationStatus, InvalidRecipient.

**Gösterilenler:** Alıcıların altında, sarı bir şeritte (InfoBar, Warning), her alıcı için bir satır, en çok 5 satır, sonra "+N uyarı daha".

| Durum | Metin (örnek) |
|---|---|
| Otomatik yanıt açık | "Elif Kaya izinde (5 Aralık'a kadar): …yanıt metni, en çok 160 karakter…" |
| Liste 25 kişi ya da daha büyük (Exchange'in varsayılan "büyük kitle" eşiği) | "Satış-Tüm 340 kişiye gidiyor." |
| Kurum dışı | Tek kişi için "ali@… kurum dışında.", liste için "Satış-Tüm listesinde 3 kurum dışı kişi var." |
| Posta kutusu dolu | "… posta kutusu dolu; ileti ulaşmayabilir." |
| Boyut sınırı | "İleti, …'nın kabul ettiği boyutu (10 MB) aşıyor." Boyut: ekler ve metin toplamının tahmini. |
| Gönderme yetkisi yok | "…'ya gönderme yetkin yok." |
| Denetimli grup | "…'ya giden iletiler bir yönetici onayından geçer." |
| Geçersiz alıcı | "… adresi bulunamadı." |
| Şirketin özel ipucu | Metin olduğu gibi, düz metin olarak. |

**Hata durumunda:** Sunucu hata verirse ya da Exchange MailTips desteklemiyorsa şerit gösterilmez, hata günlüğe yazılır. Gönderme etkilenmez.

**Demo:** Demo posta kutusu birkaç durumu döndürür: izinde bir kişi, büyük bir liste, kurum dışı bir adres.

## 2. Ek hatırlatması

**Ne zaman:** Gönder'e basıldığında, boş konu sorusundan sonra, iletide hiç ek yoksa. Mevcut eklerden ve yeni eklenenlerden biri bile varsa sorulmaz.

**Nereye bakılır**

- Konu.
- Metnin kullanıcının yazdığı kısmı. Yanıt ya da iletmede Exchange'in eklediği alıntı başlığından (`divRplyFwdMsg` ya da ilk `<hr`) sonrası alınmaz.
- İmza da alınmaz.

HTML düz metne çevrilir.

**Kelimeler:** Tam kelime olarak eşleşir, büyük-küçük harf ve Türkçe harf farkı gözetilmez:

- Türkçe: ekte, ekteki, ektedir, ekli, ekledim, eklenmiştir, ek olarak, iliştirdim, iliştirilmiştir.
- İngilizce: attached, attachment, attachments, enclosed.

Tek başına "ek" kelimesi aranmaz.

**Soru:** Başlık "Ek eklemeyi unuttun mu?". Metin: `İletinde "{kelime}" yazıyor ama ek yok.` Düğmeler:

- "Ek ekle…" (varsayılan): dosya seçiciyi açar, gönderme yapılmaz.
- "Yine de gönder".

**Ayar:** Ayarlar > Posta > "Ek hatırlatması", varsayılanı açık.

## 3. Toplantı öncesi hazırlık

**Takvim ayrıntısı:** Seçili toplantının ayrıntı bölmesine, mevcut bilgilerin altına üç bölüm eklenir. Yalnızca katılımcısı olan etkinliklerde görünür.

- **Katılım.** Sayılar: kabul, belirsiz, yanıt yok, reddetti; sıfır olanlar gösterilmez. Altında reddedenlerin ve yanıt vermeyenlerin adları, en çok 6, sonra "+N". Veri: mevcut `Attendee.Response`.
- **İlgili iletiler.** En çok 5 ileti, en yenisi üstte: konu · gönderen · göreli tarih. Tıklanınca ileti Posta'da açılır.
  - Gelen Kutusu ve Gönderilmiş Öğeler'de son 30 günde konusu toplantının konusuyla eşleşenler. RE/FW/YNT/İLT gibi önekler atılır, AQS `subject:"…"` kullanılır.
  - 5'e tamamlamak için son 7 günde katılımcılardan (kullanıcı hariç) gelen iletiler.
  - Aynı ileti iki kez gösterilmez.
  - Yüklenirken "Yükleniyor…", sonuç yoksa bölüm gizlenir.
- **Davetteki ekler.** Toplantı öğesinin ekleri, ileti eklerindeki gibi açılıp kaydedilebilir. Ek yoksa bölüm gizlenir.

**Hatırlatma bildirimi**

- "Hazırlık" düğmesi eklenir. Düğme Postacı'yı öne getirir, Takvim'i açar ve o toplantıyı seçer.
- Bildirim metnine katılım özeti eklenir ("5 kabul, 1 reddetti"). Özet ancak ayrıntı 2 saniye içinde alınabilirse eklenir, yoksa bildirim beklemeden özetsiz çıkar.

## 6. Sessiz saatler

**Ayarlar > Posta > Bildirimler'in altında** (bildirimler kapalıyken soluk):

- Sessiz saatler: aç/kapa, başlangıç ve bitiş saati (TimePicker). Varsayılan kapalı, 18:00–09:00. Bitiş başlangıçtan önceyse gece yarısını aşar.
- Hafta sonu sessiz (Cumartesi, Pazar). Varsayılan kapalı.
- Toplantıdayken sessiz: takvimde şu an meşgul ya da dışarıda olarak işaretli bir etkinlik varsa. Varsayılan kapalı.
- Yüksek önemli iletiler yine bildirilsin. Varsayılan açık.

**Davranış**

- Yeni posta geldiğinde karar verilir. Sessizse bildirim çıkmaz. Posta gelir, okunmamış sayısı ve görev çubuğu rozeti yine güncellenir.
- Etkinlik hatırlatmaları sessiz saatlerden etkilenmez.
- **Takvim sorgusu:** Yalnızca "toplantıdayken" açıksa sorulur, sonuç 5 dakika önbellekte tutulur. Sorgu başarısız olursa sessiz sayılmaz.
- **Günlük:** Bildirimin neden gösterilmediği günlüğe yazılır ("sessiz saatler"), içerik yazılmaz.

## Doğrulama

**Testler**

- MailTips yanıtının ayrıştırılması (sahte EWS sunucusuyla) ve uyarı metinlerinin seçimi: eşik, kurum dışı, satır sınırı.
- Ek kelimesi tespiti: alıntı ve imza hariç, tam kelime, Türkçe harf, olumsuz örnekler ("Ekim", "eksik", "ek" tek başına).
- İlgili ileti sorgusunun kurulması (önek temizleme, tarih) ve sonuçların birleştirilmesi.
- Katılım özeti.
- Sessiz saat kararı: gece yarısını aşan aralık, hafta sonu, toplantı, yüksek önem, bildirimler kapalı.

**Demo:** Yeni ileti penceresinde demo alıcılarıyla şerit; ek sorusu; takvimde hazırlık bölümü. Görsel kontrolü ekran kilitli olduğu için kullanıcı ofiste yapar.

## Uygulayıcıya kalanlar

- Metinlerin son hali.
- Şeridin ve bölümlerin boşlukları ve simgeleri.
- Önbellek ayrıntıları.
- Demo posta kutusunun hangi adreslerle hangi ipucunu döndüreceği.
