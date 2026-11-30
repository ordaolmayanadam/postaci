# Renk setleri: kişiselleştirme — uygulama planı

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Ayarlar'da renk seti seçme, düzenleme, içe/dışa aktarma; vurgu dahil hemen uygulanır.

**Architecture:** Saf .NET kısım ViewModels/Theming'de:
- set modeli (`ColorSet`),
- renk hesabı (`ColorMath`),
- set kitaplığı (`ColorSetLibrary`),
- düzenleyici ViewModel'i (`ColorSetEditorViewModel`).

Hepsi testlerle sınanır. App tarafında `ColorSetApplier` geçerli seti WinUI kaynaklarına yazar ve pencereleri yeniler. SettingsPage'e bir SettingsExpander eklenir.

**Tech Stack:** .NET 10, WinUI 3 (Windows App SDK 2.7), CommunityToolkit.Mvvm, xUnit (tests/ExchangeMail.Core.Tests).

**Spec:** docs/superpowers/specs/2026-11-30-renk-kisisellestirme-design.md

## Global Constraints

- **Renk biçimi:** Yalnızca `#RRGGBB`, büyük harfe çevrilir.
- **Anahtarlar:** `accent` (isteğe bağlı, `null` olabilir), `statusBusy`, `statusTentative`, `statusAway`, `statusFree`, `statusCancelled`, `importance`, `nowLine`, `messageBackground`.
- **"Windows" importance/nowLine:** Açıkta #C42B1C, koyuda #FF99A4.
- **"Postacı mavisi":**
  - Vurgu: açıkta #0D60B2, koyuda #6CB8F6.
  - statusBusy: #1A7ACF (iki temada).
  - Diğer renkler Windows'la aynı.
- **Okunabilirlik eşikleri:**
  - Vurgu: açıkta beyaza, koyuda siyaha karşı 4,5.
  - messageBackground: açıkta siyaha, koyuda beyaza karşı 4,5.
  - importance/nowLine: sayfa zeminine karşı 3 (açıkta #F3F3F3, koyuda #202020).
- **Kullanıcı setleri ve tercih:**
  - Setler: `<veri klasörü>\ColorSets\*.json`. Veri klasörü `AppInfo.DataDirectory`'dir; demo modda ayrıdır.
  - Seçili set: `preferences.json` → `colorSet`. Boş ya da bulunmayan ad "Windows" demektir.
- **İçe aktarma:** Dosya en fazla 64 KB. Ad en fazla 60 karakter, denetim karakterleri atılır. Çakışan ada " (2)", " (3)"… eklenir.
- **Hazır set kopyası:** "<ad> (özel)", çakışırsa "<ad> (özel 2)"…
- **Yüksek karşıtlık:** Vurgu yazılmaz. Sözlükteki HighContrast fırçaları sistem rengindedir.
- **Arayüz metinleri:** Hepsi `Strings.resx` (Türkçe) ve `Strings.en.resx` (İngilizce) içinde; LocalizationTests bunu denetler.
- **Satır sonları:** Dosyanın mevcut satır sonu korunur.
- **Commit:** Mesajlar Türkçe, sonunda Co-Authored-By satırı.

## Review Focus

- **Bozuk set dosyası:** `ColorSets` içinde bozuk ya da 64 KB'tan büyük bir dosya varken açılış çökmez. Dosya atlanır ve günlüğe yazılır.
- **Silinmiş seçili set:** Seçili setin dosyası dışarıdan silinmişse "Windows"a düşülür ve tercih bozulmaz.
- **Hazır set korunur:** Hazır sette renk değiştirmek gömülü seti değiştirmez. Bellekte de değişmez, çünkü `record` kopyası alınır.
- **Vurguya dönüş:** Vurgu `null`'a dönünce kaynaklardaki yedi ton kaldırılır ve Windows vurgusu geri gelir.
- **Açık yeni ileti penceresi:** Böyle bir pencere varken vurgu değişirse o pencere de yenilenir. Kapanmış pencereye dokunulmaz.

---

### Task 1: Set modeli: yeni anahtarlar, JSON yazma, Postacı mavisi

**Files:**
- Modify: `src/ExchangeMail.ViewModels/Theming/ColorSet.cs`, `src/ExchangeMail.ViewModels/Theming/Windows.json`, `src/ExchangeMail.ViewModels/ExchangeMail.ViewModels.csproj`
- Create: `src/ExchangeMail.ViewModels/Theming/PostaciMavisi.json`
- Test: `tests/ExchangeMail.Core.Tests/ColorSetTests.cs`

**Interfaces:**
- **Produces:**
  - `record ColorSetValues(string? Accent, string StatusBusy, string StatusTentative, string StatusAway, string StatusFree, string StatusCancelled, string Importance, string NowLine, string MessageBackground)`.
  - `ColorSetValues.Status(StatusKind)` olduğu gibi kalır.
  - `ColorSetValues.Get(string key)` ve `ColorSetValues.With(string key, string? value)`.
  - `static IReadOnlyList<string> ColorSet.Keys`: tablodaki sırayla 9 anahtar.
  - `ColorSet.ToJson()`: girintili; bütün anahtarlar yazılır, `accent` yoksa `null`.
  - `static IReadOnlyList<ColorSet> ColorSet.BuiltIns`: önce Windows, sonra Postacı mavisi.
  - `bool ColorSet.IsBuiltIn`: hazır setlerden biriyle aynı ada sahipse true.
  - `ColorSet.Default` = BuiltIns[0].

- [ ] **Testleri yaz.** Ekle:
  - `New_keys_fall_back_for_older_sets`: importance ve nowLine'ı olmayan bir set Windows değerlerini alır.
  - `Accent_is_optional`: yok ya da `null` olursa `Accent == null`.
  - `Accent_on_one_theme_only`: diğer temada null.
  - `Bad_accent_names_its_key`: hatada "light.accent" geçer.
  - `Json_round_trips`: Postacı mavisi `Parse(ToJson())` ile aynı seti verir, `record` eşitliği.
  - `Postaci_blue_values`: vurgu açıkta #0D60B2, koyuda #6CB8F6; statusBusy #1A7ACF; diğerleri Default ile aynı.
  - `With_changes_one_color_and_leaves_the_original`.

  Mevcut varsayılan değer testi yeni anahtarlarla güncellenir.
- [ ] **Çalıştır, başarısız olsun.** Komut: `dotnet test --project tests/ExchangeMail.Core.Tests/ExchangeMail.Core.Tests.csproj --filter ColorSetTests`. Beklenen: derleme hatası ya da FAIL.
- [ ] **Uygula.**
  - JSON'a anahtarları ekle.
  - Gömülü `PostaciMavisi.json` kaynağını csproj'a ekle: LogicalName `ExchangeMail.ViewModels.Theming.PostaciMavisi.json`.
  - `Parse`: `accent` için `null` JSON değeri kabul edilir. Accent'in yedeği yoktur, Default'tan alınmaz.
- [ ] **Çalıştır, geçsin.** Aynı komut. Beklenen: PASS.
- [ ] **Commit:** "Renk seti: vurgu, önem ve şimdi çizgisi; Postacı mavisi".

### Task 2: Renk hesabı: kontrast ve vurgu tonları

**Files:**
- Create: `src/ExchangeMail.ViewModels/Theming/ColorMath.cs`
- Test: `tests/ExchangeMail.Core.Tests/ColorMathTests.cs`

**Interfaces:**
- **Produces:**
  - `static double ColorMath.Contrast(string hexA, string hexB)`: WCAG oranı.
  - `record AccentShades(string Base, string Light1, string Light2, string Light3, string Dark1, string Dark2, string Dark3)`.
  - `static AccentShades ColorMath.Shades(string lightAccent, string darkAccent)`.
  - `static (bool Ok, double Ratio)? ColorMath.Readability(string key, bool dark, string value)`: denetlenmeyen anahtarlar için null.

- [ ] **Testleri yaz.**
  - `Contrast_known_pairs`: siyah/beyaz 21, aynı renk 1, #0D60B2/beyaz 6,3 (±0,05).
  - `Shades_keep_the_chosen_colors`: `Dark1 == lightAccent`, `Light2 == darkAccent`.
  - `Shades_are_ordered`: parlaklık Dark3 < Dark2 < Dark1 ve Light1 < Light2 < Light3.
  - `Readability_thresholds`: #0D60B2 açık accent Ok; #6CB8F6 koyu accent Ok; #FFD800 açık accent uyarı; statusBusy null; importance koyu #FF99A4 Ok.
- [ ] **Çalıştır, başarısız olsun.** Filtre `ColorMathTests`.
- [ ] **Uygula.**
  - Tonlar sRGB'de beyaz ya da siyahla karıştırılarak üretilir:
    - Dark2: Dark1 %25 siyah.
    - Dark3: Dark1 %50 siyah.
    - Light1: Light2 %20 siyah.
    - Light3: Light2 %40 beyaz.
    - Base: Dark1 ve Light2'nin ortası.
  - Bunlar testleri karşılayan ilk değerlerdir. Göz kontrolünden sonra değişebilir; değişirse ledger'a ruling yazılır.
- [ ] **Çalıştır, geçsin.**
- [ ] **Commit:** "Renk hesabı: kontrast oranı ve vurgu tonları".

### Task 3: Set kitaplığı ve tercih

**Files:**
- Create: `src/ExchangeMail.ViewModels/Theming/ColorSetLibrary.cs`
- Modify: `src/ExchangeMail.ViewModels/UserPreferences.cs` (`[ObservableProperty] private string _colorSet = "";`)
- Test: `tests/ExchangeMail.Core.Tests/ColorSetLibraryTests.cs`

**Interfaces:**
- **Produces:** `sealed class ColorSetLibrary`
  - `ctor(string directory)`.
  - `static ColorSetLibrary Shared { get; set; }`: App açılışta kurar; testlerde verilmezse yalnızca hazır setleri bilir.
  - `IReadOnlyList<ColorSet> Sets`: hazır setler, ardından kullanıcınınkiler ada göre (`StringComparer.CurrentCultureIgnoreCase`).
  - `ColorSet Current`.
  - `event EventHandler? CurrentChanged`.
  - `void Select(string? name)`: bilinmeyen ad Default seçer.
  - `ColorSet Import(string path)`: `FormatException`, ya da `IOException` "too large" atar.
  - `void Export(ColorSet set, string path)`.
  - `ColorSet Update(ColorSet set)`: Current ise olay yayınlar. Hazır set gelirse kopya ad üretir, kaydeder, seçer ve kopyayı döner.
  - `void Delete(ColorSet set)`: Current ise Default'a geçer.
  - `string UniqueName(string wanted)`.
  - `static string CleanName(string name)`.

- [ ] **Testleri yaz** (geçici klasörde).
  - `Loads_user_sets_and_skips_broken_ones`: bozuk JSON ve 70 KB dosya atlanır.
  - `Select_unknown_falls_back_to_default`.
  - `Import_names_clash_with_numbers`: "Windows" → "Windows (2)".
  - `Import_rejects_large_files`.
  - `CleanName_trims_and_limits`: denetim karakteri atılır, 60 karakter.
  - `Editing_a_built_in_makes_a_copy`: "Postacı mavisi (özel)" kaydedilir, Current olur, `ColorSet.BuiltIns` değişmez.
  - `Second_copy_is_numbered`: "(özel 2)".
  - `Delete_current_returns_to_default`.
  - `Export_then_import_round_trips`.
  - `File_names_are_safe`: "a/b:c" adı klasör içinde tek dosya üretir.
- [ ] **Çalıştır, başarısız olsun.** Filtre `ColorSetLibraryTests`.
- [ ] **Uygula.**
  - Dosya adı: `CleanName` + geçersiz dosya karakterleri `_`.
  - Aynı dosya adı varsa sonuna numara eklenir.
  - Okuma hataları `Diagnostics.Log` ile yazılır.
- [ ] **Çalıştır, geçsin.**
- [ ] **Commit:** "Renk seti kitaplığı: kullanıcı setleri, içe ve dışa aktarma".

### Task 4: Geçerli seti kullanan yerler

**Files:**
- Modify:
  - `src/ExchangeMail.ViewModels/MailFormat.cs:93`: `DarkPageBackground => ColorSetLibrary.Shared.Current.Dark.MessageBackground`.
  - `src/ExchangeMail.ViewModels/DarkMessageColors.cs:28`: `Page` her `Apply` çağrısında geçerli zeminden hesaplanır; son değere göre önbellek tutulur.
  - `src/ExchangeMail.App/Helpers/Palette.cs:29`: `ColorSetLibrary.Shared.Current`.
- Test: `tests/ExchangeMail.Core.Tests/DarkMessageTests.cs`

**Interfaces:**
- **Consumes:** Task 3'ün `ColorSetLibrary.Shared` ve `Current` üyeleri.

- [ ] **Test yaz.** `Page_follows_the_current_set`:
  - Zemini #102030 olan bir set seçilir.
  - `Apply("<div style=\"background:#ffffff\">")` sonucu #102030'a yakın bir zemin verir.
  - Test sonunda Default'a dönülür.
- [ ] **Çalıştır, başarısız olsun.**
- [ ] **Uygula.**
- [ ] **Bütün testleri çalıştır.** Komut: `dotnet test --project tests/ExchangeMail.Core.Tests/ExchangeMail.Core.Tests.csproj`. Beklenen: hepsi PASS.
- [ ] **Commit:** "İleti zemini ve durum renkleri geçerli setten".

### Task 5: Seti WinUI'ye uygulama

**Files:**
- Create: `src/ExchangeMail.App/Helpers/ColorSetApplier.cs`
- Modify:
  - `App.xaml`: tema sözlüklerine `ImportanceBrush` ve `NowLineBrush`.
    - Default ve Light: `SolidColorBrush`, başlangıç değerleri Windows setinden.
    - HighContrast: `{ThemeResource SystemColorHighlightColor}`.
    - `NowLineStyle` Fill → `NowLineBrush`.
  - `Views/MailPage.xaml:351,560`: Foreground → `{ThemeResource ImportanceBrush}`.
  - `App.xaml.cs`: açılışta Library'yi kur, `Select(Preferences.ColorSet)`, `ColorSetApplier.Apply()`; bunların hepsi MainWindow'dan önce.
  - `Views/ComposeWindow.xaml.cs`: açık pencereler listesine kaydol ve çık.
  - `Controls/WeekGridView.cs`, `Controls/StatusSwatch.cs`: `CurrentChanged` → yeniden çiz. Abonelik Loaded'da kurulur, Unloaded'da bırakılır.
  - `Helpers/HtmlViewer.cs`, `Controls/HtmlEditor.cs`: `CurrentChanged` → koyu zemini yenile.

**Interfaces:**
- **Consumes:** `ColorSetLibrary.Shared`, `ColorMath.Shades`.
- **Produces:**
  - `static class ColorSetApplier`.
  - `Apply()`: sözlük fırçaları ve vurgu.
  - `Refresh()`: açık pencerelerin teması karşıta alınıp geri döndürülür.
  - `static void Track(Window)`.

- [ ] **Uygula.**
  - Sözlükteki fırçanın `Color`'ı yerinde değiştirilir; `ThemeDictionaries["Default"]` koyu, `"Light"` açık değeri alır.
  - Vurgu:
    - Accent varsa, yüksek karşıtlık kapalıyken, yedi `SystemAccentColor*` anahtarı `Application.Current.Resources`'a yazılır.
    - Biri eksikse eksik tema mevcut sistem vurgusundan alınır: `UISettings.GetColorValue(UIColorType.AccentDark1/AccentLight2)`.
    - Accent yoksa anahtarlar kaldırılır.
  - `Refresh` yalnızca vurgu değiştiyse yapılır.
  - `CurrentChanged` → `Apply` + gerekiyorsa `Refresh`.
- [ ] **Derle.** Komut: `dotnet build src/ExchangeMail.App/ExchangeMail.App.csproj -c Debug -r win-x64 -p:Platform=x64`. Beklenen: 0 uyarı, 0 hata. Postacı Dev açıksa kullanıcıdan kapatması istenir.
- [ ] **Demo spike.**
  - `--demo` koyu ve açık temada açılır.
  - Kod geçici olarak Postacı mavisini seçer ya da tercih dosyasına `colorSet` yazılır.
  - Kontrol: düğme vurgusu, okunmamış işareti, takvim bugün etiketi.
  - Çalışma anında Select ile değiştirme Task 6'da denenir.
- [ ] **Commit:** "Renk seti: vurgu ve önem renkleri uygulamaya yazılır".

### Task 6: Ayarlar bölümü

**Files:**
- Create:
  - `src/ExchangeMail.ViewModels/Theming/ColorSetEditorViewModel.cs`
  - `tests/ExchangeMail.Core.Tests/ColorSetEditorTests.cs`
- Modify:
  - `SettingsViewModel.cs`: `public ColorSetEditorViewModel Colors { get; }`.
  - `Views/SettingsPage.xaml` ve `.xaml.cs`: Tema kartının altına bir SettingsExpander.
  - `Strings.resx`, `Strings.en.resx`.

**Interfaces:**
- **Produces:** `ColorSetEditorViewModel(ColorSetLibrary)`
  - `ObservableCollection<ColorSet> Sets`.
  - `ColorSet Selected`: TwoWay; seçim `Library.Select` + `Preferences.ColorSet`.
  - `IReadOnlyList<ColorRowViewModel> Rows`: `Key`, `Label`, `Light`, `Dark`.
  - `ColorRowViewModel.Note(bool dark)` → `string?`: okunabilirlik notu metni.
  - `bool CanDelete` (!IsBuiltIn).
  - `void SetColor(string key, bool dark, string? value)`: kitaplığa `Update`.
  - `ImportAsync(string path)`, `Export(string path)`, `Delete()`.
  - `string? Error`.

- [ ] **Testleri yaz.**
  - `Changing_a_built_in_selects_its_copy`.
  - `Rows_follow_the_selected_set`.
  - `Import_error_names_the_key`: `Error` "dark.statusBusy" içerir.
  - `Delete_hidden_for_built_ins`.
  - `Notes_for_checked_keys_only`.
- [ ] **Çalıştır, başarısız olsun.**
- [ ] **ViewModel'i uygula.**
- [ ] **Çalıştır, geçsin.**
- [ ] **XAML.**
  - Örnek şerit.
  - 9 satır, her birinde iki renk düğmesi; tıklanınca Flyout içinde `ColorPicker` açılır (`IsAlphaEnabled=False`, onaltılık giriş açık).
  - Seçicinin altında not metni; vurgu satırında "Windows vurgusunu kullan" düğmesi.
  - İçe aktar / Dışa aktar / Sil.
  - InfoBar: hata ve yüksek karşıtlık notu.
  - `ColorChanged` yalnızca örneği günceller. 300 ms sessizlik ya da Flyout kapanması `SetColor`'ı çağırır.
  - Dosya seçicileri ComposeWindow'daki gibi `InitializeWithWindow` ile açılır.
- [ ] **Bütün testler ve derleme.** Beklenen: hepsi PASS, 0 uyarı.
- [ ] **Demo.**
  - Ayarlar'da set değiştir: vurgu anında değişir.
  - Bir rengi değiştir: "(özel)" kopyası oluşur.
  - Dışa aktar, sonra içe aktar.
  - Açık bir yeni ileti penceresiyle vurgu değiştir.
  - Görüntüler PrintWindow ile, yalnızca demo pencerelerinden alınır.
- [ ] **Commit:** "Ayarlar: renk seti düzenleyicisi".
