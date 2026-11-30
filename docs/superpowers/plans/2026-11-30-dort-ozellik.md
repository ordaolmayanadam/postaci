# Dört özellik — uygulama planı

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:executing-plans to implement this plan task-by-task.

**Goal:** Alıcı uyarıları, ek hatırlatması, toplantı hazırlığı ve sessiz saatler.

**Architecture:**
- Kararlar ViewModels'te saf işlevler olarak yazılır ve testlerle sınanır.
- EWS çağrıları Core'da, görünüm App'te.
- Her özellik ayrı bir commit.

**Spec:** docs/superpowers/specs/2026-11-30-dort-ozellik-design.md

## Global Constraints

- **Metinler:** Yeni metinler `Strings.resx` (Türkçe) ve `Strings.en.resx` (İngilizce) içinde.
- **Günlük:** İleti içeriği günlüğe yazılmaz.
- **Engelleme yok:** Uyarılar göndermeyi engellemez.
- **Ek kelimeleri:** Türkçe ve İngilizce listeler, arayüz dilinden bağımsız olarak birlikte aranır. Tam kelime, Türkçe harf katlamalı (`SettingsSearch.Fold`).
- **Büyük liste eşiği:** 25. **Uyarı şeridi:** En çok 5 satır.
- **Gecikmeler:** MailTips 800 ms. Hazırlık özeti 2 s. Takvim meşgul önbelleği 5 dk.
- **Sessiz saatler varsayılanları:** Kapalı, 18:00–09:00, hafta sonu kapalı, toplantı kapalı, yüksek önem açık.

## Review Focus

- **Ek ama yalnızca alıntıda:** Alıntıda "ekte" geçen bir yanıtta soru çıkmaz.
- **Gece yarısını aşan aralık:** 18:00–09:00 aralığında 08:59 sessizdir, 09:00 değildir.
- **Çözülemeyen adresler:** Yazım sürerken MailTips isteği yapılmaz.
- **Önceki ileti yükleniyor:** Ayrıntı yüklenirken başka bir toplantı seçilirse eski sonuç yeni toplantıya yazılmaz.
- **Sunucu hata verirse:** MailTips ve ilgili iletilerde sessizce boş kalır.

---

### Task 1: Ek hatırlatması

**Interfaces:**
- **Produces:**
  - `static string? AttachmentReminder.Find(string subject, string html)`: eşleşen kelimeyi döner; null, soru gerekmediği anlamına gelir.
  - `UserPreferences.AttachmentReminder` (bool, varsayılan true).
  - `ComposeViewModel.AskAttachmentAsync`: `Func<string, Task<AttachmentChoice>>`.
  - `enum AttachmentChoice { AddAttachment, SendAnyway, Cancel }`.
  - `ComposeViewModel.AttachRequested` (event).
- **Testler:**
  - Kelime eşleşmeleri ve olumsuz örnekler ("Ekim", "eksik", "ek").
  - Alıntı (`divRplyFwdMsg` ya da ilk `<hr`) ve imza (`id="Signature"` bölümü) hariç tutulur.
  - Konuda eşleşme kabul edilir.
  - Gönderme: ek varken ya da ayar kapalıyken sorulmaz.

### Task 2: Sessiz saatler

**Interfaces:**
- **Produces:**
  - `static bool QuietHours.IsQuiet(UserPreferences p, DateTime now, bool high, bool? busy)`.
  - Tercihler: `QuietHoursEnabled`, `QuietStart` ("18:00"), `QuietEnd` ("09:00"), `QuietWeekends`, `QuietInMeetings`, `NotifyHighImportance`.
  - `EwsClient.IsBusyAsync(DateTimeOffset at)`: takvim görünümü.
- **Testler:** Aralık, gece yarısını aşma, hafta sonu, meşgul, yüksek önem, kapalı.

### Task 3: Alıcı uyarıları

**Interfaces:**
- **Produces:**
  - `EwsClient.GetMailTipsAsync(string sendingAs, IReadOnlyList<string> recipients)` → `IReadOnlyList<RecipientMailTips>`.
  - `static IReadOnlyList<string> MailTipsText.Lines(IReadOnlyList<RecipientMailTips> tips, long messageBytes)`.
  - `ComposeViewModel.MailTips` (string listesi).
  - `ComposeViewModel.HasMailTips`.
- **Testler:** Sahte sunucuyla ayrıştırma, metin seçimi, eşik, satır sınırı.

### Task 4: Toplantı hazırlığı

**Interfaces:**
- **Produces:**
  - `CalendarEventDetail.Attachments`.
  - `static string AttendanceSummary.Text(...)`.
  - `static string RelatedMail.SubjectQuery(string subject)`.
  - `CalendarViewModel.Detail` içinde ilgili iletiler.
  - Bildirimde "prep" eylemi.
- **Testler:** Özet, önek temizleme, birleştirme, eski seçimin sonucunun atılması.
