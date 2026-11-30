# Ayarlar: solda bölüm listesi — uygulama planı

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:executing-plans to implement this plan task-by-task.

**Goal:** Ayarlar'da solda bölüm listesi ve arama; sağda yalnızca seçili bölüm.

**Architecture:**
- `SettingsPage` tek sayfa kalır.
- Her bölümün kartları adlı bir StackPanel'de toplanır. Soldaki `ListView` bunların görünürlüğünü seçer.
- Arama eşleştirmesi `ViewModels/SettingsSearch` içindeki saf bir işlevdir.
- Arama dizini kart başlık ve açıklamalarından, çalışma anında kurulur.

**Tech Stack:** WinUI 3, CommunityToolkit SettingsControls, xUnit.

**Spec:** docs/superpowers/specs/2026-11-30-ayarlar-bolumleri-design.md

## Global Constraints

- **Bölüm sırası:** Posta, Takvim, Otomatik yanıtlar, Görünüm, Yazı tipleri, Uygulama, Hesap, Hakkında. Mevcut metin anahtarları kullanılır: `Nav_Mail`, `Nav_Calendar`, `Settings_AutoReplies`, `Settings_Appearance`, `Settings_Fonts`, `Settings_Application`, `Settings_Account`, `Settings_About`.
- **Sol bölme:** Yaklaşık 220 px.
- **İlk bölüm:** Posta.
- **Arama:**
  - Türkçe harfler katlanarak eşleşir: ç→c, ğ→g, ı/İ/I→i, ö→o, ş→s, ü→u. Büyük-küçük harf farkı gözetilmez.
  - Sorgudaki kelimelerin hepsi başlıkta ya da açıklamada geçmelidir.
- **Metinler:** Yeni metinler Türkçe ve İngilizce kaynak dosyalarına eklenir.

## Review Focus

- **Başlıksız kartlar:** Örnek ya da not kartları gibi başlığı olmayan kartlar arama sonucunda görünmez.
- **Kapalı açılır kart:** Açılır bir kartın içindeki ayar seçilirse kart açılır ve ayar görünür alana kaydırılır.
- **Aynı ada sahip ayarlar:** Örneğin iki "Yazı tipi" kartı. Bölüm adıyla ayırt edilir.

---

### Task 1: Arama eşleştirmesi

**Files:**
- Create: `src/ExchangeMail.ViewModels/SettingsSearch.cs`
- Test: `tests/ExchangeMail.Core.Tests/SettingsSearchTests.cs`

**Interfaces:**
- **Produces:**
  - `static string SettingsSearch.Fold(string text)`.
  - `static bool SettingsSearch.Matches(string query, params string?[] texts)`. Boş ya da yalnızca boşluk içeren sorgu false döner.

- [ ] **Testleri yaz.**
  - `"görünüm"` sorgusu `"GORUNUM"` ile eşleşir.
  - `"isik"` sorgusu `"Işık"` ile, `"İmza"` sorgusu `"imza"` ile eşleşir.
  - `"koyu ileti"` sorgusu `"Koyu ileti gövdeleri"` ile eşleşir.
  - Açıklamada eşleşme kabul edilir.
  - `"koyu xyz"` sorgusu eşleşmez.
  - Boş sorgu ve null metinler false döner.
- [ ] **Çalıştır, başarısız olsun.**
- [ ] **Uygula.**
- [ ] **Çalıştır, geçsin.**
- [ ] **Commit.**

### Task 2: Bölüm listesi ve arama

**Files:**
- Modify: `src/ExchangeMail.App/Views/SettingsPage.xaml`, `src/ExchangeMail.App/Views/SettingsPage.xaml.cs`
- Create: `src/ExchangeMail.App/Views/SettingsPage.Sections.cs`
- Modify: `Strings.resx`, `Strings.en.resx`
  - `Settings_Search`: "Ayar ara" / "Search settings"
  - `Settings_SearchNoResults`: "Sonuç yok" / "No results"

- [ ] **XAML.**
  - Sayfa iki sütun olur.
  - Sol sütun: başlık, `AutoSuggestBox`, bölüm `ListView`. Liste öğelerinde simge ve ad bulunur.
  - Sağ sütun: bölüm başlığı (`AutomationProperties.LiveSetting="Polite"`) ve `ScrollViewer`. Bunun içinde InfoBar'lar ve sekiz adlı bölüm paneli yer alır.
  - Eski bölüm başlıkları kalkar.
- [ ] **Kod.**
  - Bölüm seçimi: panel görünürlüğü, başlık ve kaydırma başa döner.
  - Arama dizini: her paneldeki SettingsCard ve SettingsExpander ile açılır kartların `Items`'ı; başlığı metin olanlar alınır.
  - Öneri seçimi: bölümü seçer, gerekiyorsa açılır kartı açar, `StartBringIntoView` çağırır ve odağı karta verir.
- [ ] **Derle ve testleri çalıştır.** Beklenen: 0 uyarı, bütün testler PASS.
- [ ] **Demo.** Çökme olmamalı. Oturum açıksa geçiş ve arama UI Automation ile denenir.
- [ ] **Commit, push.**
