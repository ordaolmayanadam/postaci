# Ayarlar: solda bölüm listesi (kısa tasarım)

## Amaç

Ayarlar sayfası sekiz bölümle tek bir uzun kaydırmaya dönüştü. Windows Ayarlar'daki gibi solda bölümler, sağda seçili bölümün ayarları gösterilsin. İstenen ayar aranarak da bulunabilsin.

## Hedefler, hedef dışı

**Hedefler**

- Solda bölüm listesi, sağda yalnızca seçili bölüm.
- Listenin üstünde bir ayar arama kutusu.

**Hedef dışı**

- Ayarların kendisini değiştirmek: metinler, davranış, ViewModel.
- Bölümleri ayrı sayfalara bölmek.
- Dar pencerede listeyi gizlemek.

## Yaklaşımlar

| | Yaklaşım | Değerlendirme |
|---|---|---|
| A | Solda bölüm listesi | **Kullanıcının seçimi.** Ana gezinti çubuğu yalnızca simgeli (LeftCompact), yani ikinci sütun Posta'daki klasör bölmesi gibi durur. |
| B | Üstte sekmeler | Sekiz sekme dar pencereye sığmaz, arama için yer az. |

**Uygulama biçimi (benim kararım):** `SettingsPage` tek sayfa kalır. Her bölümün kartları kendi panelinde toplanır. Soldaki liste hangi panelin görüneceğini seçer.

Bağlamalar, imza düzenleyicisi ve renk seti bölümü olduğu gibi kalır. Bölümleri ayrı sayfalara (Frame) bölmek aynı sonucu çok daha büyük bir değişiklikle verirdi.

## Tasarım

**Sol bölme**

- Genişlik yaklaşık 220 px.
- Üstte "Ayarlar" başlığı, altında arama kutusu (`AutoSuggestBox`).
- Altında sekiz bölüm, simgeleriyle, bu sırayla:
  1. Posta
  2. Takvim
  3. Otomatik yanıtlar
  4. Görünüm
  5. Yazı tipleri
  6. Uygulama
  7. Hesap
  8. Hakkında
- Seçili bölümün solunda vurgu çizgisi. Bu, WinUI liste seçiminin kendi görünümüdür.

**Sağ bölme**

- Üstte bölümün adı başlık olarak.
- Altında o bölümün kartları, bugünkü haliyle.
- Kaydırma yalnızca sağ bölmede olur.
- Kaydetme hatası ve bilgi şeritleri her bölümün üstünde görünür.

**Açılış:** İlk açılışta Posta bölümü seçilir. Uygulama açık kaldıkça son seçilen bölüm hatırlanır, çünkü sayfa önbellekte kalıyor. Kalıcı olarak saklanmaz.

**Arama**

- Her kartın başlığı ve açıklaması aranır. Açılır kartların içindeki alt kartlar da dahildir.
- Büyük-küçük harf ve Türkçe karakter farkı gözetilmez ("i" ve "İ" aynı sayılır).
- Öneriler "Ayar adı · Bölüm" biçiminde listelenir.
- Bir öneri seçilince o bölüm açılır, kart görünür alana kaydırılır ve klavye odağı karta geçer.
- Eşleşme yoksa "Sonuç yok" yazar.

**Erişilebilirlik:**

- Bölüm listesi ve arama kutusu klavyeyle kullanılabilir.
- Bölüm değişince sağ bölmenin başlığı ekran okuyucuya bildirilir.

## Doğrulama

- **Testler:** Arama eşleştirmesi saf bir işlev olarak sınanır:
  - Türkçe ve büyük-küçük harf farkı;
  - açıklamada eşleşme;
  - boş sorgu.
- **Demo:** Bölümler arasında geçiş, arama ve öneri seçimi, açık ve koyu tema. Ekran kilitliyse görüntüyü sen ofiste kontrol edersin.

## Uygulayıcıya kalanlar

- Simgelerin seçimi.
- Boşluklar.
- Arama önerilerinin en çok kaç tane gösterileceği.
