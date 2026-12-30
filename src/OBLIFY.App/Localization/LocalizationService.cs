using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Text.Json;

namespace OBLIFY.App.Localization;

/// <summary>Small runtime localization catalog for the desktop UI.</summary>
public sealed class LocalizationService : INotifyPropertyChanged
{
    private static readonly string SettingsPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "OBLIFY", "language.json");

    public static LocalizationService Instance { get; } = new();
    private string _language = "en";
    public event PropertyChangedEventHandler? PropertyChanged;
    public string Language => _language;

    private static readonly IReadOnlyDictionary<string, string> Russian = new Dictionary<string, string>
    {
        ["language"] = "ЯЗЫК", ["language_description"] = "Выберите язык интерфейса OBLIFY.",
        ["window_title"] = "OBLIFY — Твоя музыка. Твой мир.",
        ["home"] = "Главная", ["your_collection"] = "ВАША КОЛЛЕКЦИЯ",
        ["your_library"] = "Моя медиатека",
        ["your_local_collection_organized_in_one_place"] = "Вся ваша локальная музыкальная коллекция в одном месте.",
        ["details_panel"] = "Панель сведений",
        ["select_or_paste_a_music_folder_path"] = "Выберите или вставьте путь к музыкальной папке…",
        ["browse"] = "Обзор…", ["scan_folder"] = "Сканировать папку", ["cancel"] = "Отмена",
        ["saved_music_folders"] = "СОХРАНЁННЫЕ МУЗЫКАЛЬНЫЕ ПАПКИ",
        ["remove_folder_from_library_sources"] = "Удалить папку из источников медиатеки",
        ["folders_remembered_between_launches"] = "Папки сохраняются между запусками. Удаление папки не удаляет её треки и аудиофайлы.",
        ["playlists"] = "ПЛЕЙЛИСТЫ", ["new_playlist"] = "Новый плейлист",
        ["rename"] = "Переименовать", ["add_current_page"] = "Добавить текущую страницу",
        ["play_playlist"] = "Воспроизвести плейлист", ["tracks"] = "ТРЕКИ",
        ["search_title_artist_album"] = "Поиск по названию, исполнителю или альбому…",
        ["add_page_to_playlist"] = "Добавить страницу в плейлист",
        ["toggle_liked_song"] = "Добавить в избранное / убрать из избранного",
        ["queue"] = "Очередь", ["play"] = "Играть", ["info"] = "Инфо",
        ["inspect_audio_file"] = "Сведения об аудиофайле",
        ["previous"] = "← Назад", ["next"] = "Вперёд →",
        ["listening_history"] = "История прослушивания",
        ["recent_listening_sessions_stored_locally"] = "Недавние прослушивания, сохранённые локально.",
        ["from_yyyy_mm_dd"] = "С даты ГГГГ-ММ-ДД", ["to_yyyy_mm_dd"] = "По дату ГГГГ-ММ-ДД",
        ["search_title_artist_album_plain"] = "Поиск по названию, исполнителю, альбому",
        ["clear"] = "Очистить", ["refresh_history"] = "Обновить историю",
        ["music_calendar"] = "Музыкальный календарь",
        ["listening_activity_day_by_day"] = "Ваша музыкальная активность по дням.",
        ["monthly_overview"] = "ЗА МЕСЯЦ", ["daily_activity"] = "АКТИВНОСТЬ ПО ДНЯМ",
        ["refresh"] = "↻ Обновить",
        ["calendar_tiles_explain"] = "Каждая ячейка показывает прослушивания и уникальные треки за день. Полоса активности визуально ограничена 20 прослушиваниями.",
        ["audio_inspector"] = "Аудиоинспектор",
        ["technical_details_metadata"] = "Технические характеристики и метаданные исходного аудиофайла.",
        ["select_audio_file"] = "ВЫБЕРИТЕ АУДИОФАЙЛ",
        ["search_all_tracks"] = "Поиск треков по названию, исполнителю или альбому…",
        ["search"] = "Найти", ["inspect"] = "Проверить",
        ["batch_tag_editor"] = "МАССОВОЕ ИЗМЕНЕНИЕ ТЕГОВ",
        ["batch_tag_editor_explain"] = "Изменения применяются ко всем трекам в результатах поиска. Оставьте поле пустым, чтобы сохранить текущее значение.",
        ["new_title"] = "Новое название", ["new_artist"] = "Новый исполнитель",
        ["new_album"] = "Новый альбом", ["album_artist"] = "Исполнитель альбома",
        ["genre"] = "Жанр", ["composer"] = "Композитор", ["year"] = "Год",
        ["track_number"] = "Номер трека", ["disc_number"] = "Номер диска", ["bpm_optional"] = "BPM (необязательно)",
        ["preview_changes"] = "Предпросмотр изменений", ["apply_to_all_results"] = "Применить ко всем результатам",
        ["confirm_batch_edit"] = "Я проверил предварительный просмотр и подтверждаю изменение всех показанных результатов",
        ["backup_before_edit"] = "Перед изменением каждого файла создаётся побайтовая резервная копия. Если обработка любого файла завершится ошибкой, OBLIFY попытается восстановить все ранее изменённые файлы.",
        ["per_file_csv_import"] = "ИМПОРТ CSV ДЛЯ ОТДЕЛЬНЫХ ФАЙЛОВ",
        ["import_tag_changes_csv"] = "Импортировать изменения тегов из CSV…",
        ["confirm_csv_changes"] = "Я проверил и подтверждаю все изменения из CSV",
        ["apply_imported_csv"] = "Применить импортированные изменения CSV",
        ["container"] = "КОНТЕЙНЕР", ["mime_type"] = "MIME-ТИП", ["duration"] = "ДЛИТЕЛЬНОСТЬ",
        ["file_size"] = "РАЗМЕР ФАЙЛА", ["bitrate"] = "БИТРЕЙТ", ["sample_rate"] = "ЧАСТОТА ДИСКРЕТИЗАЦИИ",
        ["bit_depth"] = "ГЛУБИНА БИТ", ["channels"] = "КАНАЛЫ", ["title"] = "НАЗВАНИЕ",
        ["artist"] = "ИСПОЛНИТЕЛЬ", ["album"] = "АЛЬБОМ", ["genre_year"] = "ЖАНР / ГОД",
        ["last_modified"] = "ИЗМЕНЁН", ["codec"] = "КОДЕК", ["tag_quality"] = "КАЧЕСТВО ТЕГОВ",
        ["audio_library_tools"] = "Инструменты медиатеки", ["library_tools"] = "Инструменты медиатеки",
        ["library_audit_explain"] = "Поиск точных дубликатов, недоступных файлов и неполных метаданных. Проверка ничего не удаляет и не изменяет.",
        ["run_full_library_audit"] = "Проверить всю медиатеку",
        ["duplicate_detection_explain"] = "Для поиска точных дубликатов вычисляются SHA-256-хеши файлов целиком. На больших медиатеках это может занять время. Отсутствующие и нечитаемые файлы отмечаются отдельно.",
        ["exact_duplicate_groups"] = "ГРУППЫ ПОЛНЫХ ДУБЛИКАТОВ", ["audit_findings"] = "РЕЗУЛЬТАТЫ ПРОВЕРКИ",
        ["statistics"] = "Статистика", ["listening_habits_over_time"] = "Ваша музыкальная статистика за всё время.",
        ["all_time_listening"] = "ЗА ВСЁ ВРЕМЯ", ["listening_calendar"] = "КАЛЕНДАРЬ ПРОСЛУШИВАНИЙ",
        ["statistics_calendar_explain"] = "Ячейки показывают количество прослушиваний за день. Полоса визуально ограничена 10 прослушиваниями.",
        ["top_tracks"] = "ПОПУЛЯРНЫЕ ТРЕКИ", ["top_artists"] = "ПОПУЛЯРНЫЕ ИСПОЛНИТЕЛИ",
        ["oblify_wrapped"] = "OBLIFY Wrapped", ["personal_music_recap"] = "Персональный обзор музыки, которую вы действительно слушали.",
        ["export_png"] = "Экспорт PNG", ["export_pdf"] = "Экспорт PDF", ["monthly"] = "За месяц",
        ["yearly"] = "За год", ["previous_period"] = "Предыдущий период", ["next_period"] = "Следующий период",
        ["your_listening_story"] = "ВАША МУЗЫКАЛЬНАЯ ИСТОРИЯ", ["peak_day"] = "САМЫЙ АКТИВНЫЙ ДЕНЬ",
        ["most_active_hour"] = "САМЫЙ АКТИВНЫЙ ЧАС", ["your_top_track"] = "ВАШ ГЛАВНЫЙ ТРЕК",
        ["period_vs_previous"] = "СРАВНЕНИЕ С ПРОШЛЫМ ПЕРИОДОМ", ["music_dna"] = "МУЗЫКАЛЬНОЕ ДНК",
        ["top_albums"] = "ПОПУЛЯРНЫЕ АЛЬБОМЫ", ["settings"] = "Настройки",
        ["privacy_data_safety_preferences"] = "Конфиденциальность, безопасность данных и настройки приложения.",
        ["discord_rich_presence"] = "СТАТУС DISCORD", ["discord_presence_explain"] = "Показывать текущий трек, исполнителя и альбом в профиле Discord, включая индикатор оставшегося времени.",
        ["enable_discord_rich_presence"] = "Включить Discord Rich Presence",
        ["discord_setup_instructions"] = "Для включения создайте приложение OBLIFY в Discord Developer Portal, скопируйте Application ID в OBLIFY_DISCORD_CLIENT_ID и перезапустите программу. Дополнительно можно задать OBLIFY_DISCORD_LARGE_IMAGE_KEY — имя загруженного изображения.",
        ["local_data"] = "ЛОКАЛЬНЫЕ ДАННЫЕ",
        ["local_data_explain"] = "Медиатека, плейлисты, избранное и история прослушивания хранятся в локальной базе SQLite на этом устройстве.",
        ["create_database_backup"] = "Создать резервную копию базы",
        ["restore_a_backup"] = "ВОССТАНОВЛЕНИЕ ИЗ КОПИИ",
        ["restore_explain"] = "Восстановление заменит текущую медиатеку, плейлисты, избранное, историю и состояние плеера. Перед этим автоматически создаётся резервная копия текущей базы.",
        ["confirm_database_replace"] = "Я понимаю, что текущая локальная база данных будет заменена",
        ["choose_backup_restore"] = "Выбрать копию и восстановить…",
        ["restore_only_oblify_backups"] = "Восстанавливайте только копии, созданные OBLIFY. Перед использованием файл проверяется на целостность.",
        ["backup_location"] = "Копии сохраняются в Documents/OBLIFY/Backups. Перед сохранением проверяется целостность SQLite.",
        ["audio_quality_mode"] = "РЕЖИМ КАЧЕСТВА ЗВУКА",
        ["use_wasapi_exclusive"] = "Использовать WASAPI Exclusive (Windows)",
        ["audio_output_restart_required"] = "Перезапустите OBLIFY, чтобы применить изменение аудиовывода.",
        ["exclusive_audio_mode"] = "WASAPI Exclusive — прямой вывод без системного микшера Windows.",
        ["exclusive_audio_explain"] = "В Windows OBLIFY использует эксклюзивный режим WASAPI. Программная громкость зафиксирована на 100%, чтобы не изменять сигнал. Регулируйте громкость на ЦАП, усилителе или самом устройстве. Поддержка исходной частоты и разрядности зависит от декодера, драйвера и аудиоустройства; абсолютная гарантия Bit-Perfect для всех файлов невозможна.",
        ["hardware_volume_note"] = "Громкость регулируется на устройстве вывода.",
        ["shared_audio_mode"] = "Используется системный аудиовывод. ОС или драйвер могут выполнять микширование и преобразование формата.",
        ["audio_output"] = "ВЫВОД ЗВУКА",
        ["choose_audio_output"] = "Выберите устройство вывода звука. Если нет особых требований, рекомендуется системное устройство по умолчанию.",
        ["audio_output_recovery_explain"] = "Если выбранное устройство станет недоступно, OBLIFY попытается продолжить воспроизведение через системное устройство по умолчанию. Список устройств зависит от аудиодвижка.",
        ["application_updates"] = "ОБНОВЛЕНИЯ ПРИЛОЖЕНИЯ", ["check_for_updates"] = "Проверить обновления",
        ["updates_explain"] = "Обновления загружаются с официальных релизов OBLIFY на GitHub и проверяются по SHA-256. Затем приложение закрывается, заменяет свои файлы и перезапускается. Удалять приложение или запускать установщик не нужно. Медиатека, плейлисты и история сохраняются.",
        ["now_playing"] = "СЕЙЧАС ИГРАЕТ", ["playback_queue"] = "ОЧЕРЕДЬ ВОСПРОИЗВЕДЕНИЯ",
        ["shuffle"] = "Перемешать", ["liked_songs"] = "ИЗБРАННОЕ",
        ["remove_from_liked_songs"] = "Убрать из избранного", ["recently_played"] = "НЕДАВНО ПРОСЛУШАНО",
        ["pause"] = "Пауза", ["stop"] = "Стоп", ["volume"] = "Громкость"
    };

    private LocalizationService()
    {
        try
        {
            if (File.Exists(SettingsPath))
            {
                using var document = JsonDocument.Parse(File.ReadAllText(SettingsPath));
                if (document.RootElement.TryGetProperty("language", out var language) &&
                    language.GetString() is { } value && value is "en" or "ru")
                    _language = value;
            }
        }
        catch { /* A damaged preferences file must not prevent startup. */ }
    }

    public void SetLanguage(string language)
    {
        var normalized = language is "ru" or "Русский" ? "ru" : "en";
        if (_language == normalized) return;
        _language = normalized;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(SettingsPath)!);
            File.WriteAllText(SettingsPath, JsonSerializer.Serialize(new { language = _language }));
        }
        catch { /* Localization remains active for this session even if preferences cannot be saved. */ }
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Language)));
    }

    public string Translate(string key, string fallback) =>
        _language == "ru" && Russian.TryGetValue(key, out var translation) ? translation : fallback;
}
