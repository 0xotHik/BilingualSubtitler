using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Forms;

namespace BilingualSubtitler
{
    /// <summary>
    /// Язык интерфейса приложения.
    /// </summary>
    public enum InterfaceLanguage
    {
        Russian = 0,
        English = 1
    }

    /// <summary>
    /// Локализация интерфейса.
    /// Переводы берутся из встроенных текстовых файлов каталога BilingualSubtitler\Localization
    /// (формат описан в Localization\README.md).
    /// Если перевода нет, текст остаётся таким, каким его задал конструктор форм, то есть русским,
    /// и приложение работает как раньше.
    /// </summary>
    internal static class Loc
    {
        /// <summary>
        /// Имя свойства настроек, в котором сохраняется выбранный язык интерфейса.
        /// </summary>
        public const string LanguageSettingsKey = "InterfaceLanguage";

        public const string RussianSettingsValue = "Russian";
        public const string EnglishSettingsValue = "English";

        private const string TranslationFileSuffix = ".en.txt";
        private const string ControlsFileKind = "controls";
        private const string TextsFileKind = "texts";
        private const string KindDirectivePrefix = "#kind=";

        // Суффикс ключа заголовка самой формы и префикс ключа колонки DataGridView.
        private const string FormCaptionKeySuffix = ".__Text";
        private const string DataGridViewColumnKeyPrefix = ".#";

        // ConditionalWeakTable TValue обязан быть ссылочным типом, поэтому метка - строка.
        private const string MarkedValue = "marked";

        // Ключ: "<имя класса формы или UserControl>.<имя контрола>" - английский текст.
        private static readonly Dictionary<string, string> s_controlTexts =
            new Dictionary<string, string>(StringComparer.Ordinal);

        // Ключ: русский текст - перевод (и обратная таблица).
        private static readonly Dictionary<string, string> s_russianToEnglish =
            new Dictionary<string, string>(StringComparer.Ordinal);
        private static readonly Dictionary<string, string> s_englishToRussian =
            new Dictionary<string, string>(StringComparer.Ordinal);

        private static readonly ConditionalWeakTable<Control, string> s_originalControlTexts =
            new ConditionalWeakTable<Control, string>();
        private static readonly ConditionalWeakTable<DataGridViewColumn, string> s_originalColumnTexts =
            new ConditionalWeakTable<DataGridViewColumn, string>();
        private static readonly ConditionalWeakTable<Control, string> s_textChangedIsHooked =
            new ConditionalWeakTable<Control, string>();

        // Контролы, у которых текст является подписью интерфейса (а не данными).
        private static readonly ConditionalWeakTable<Control, string> s_interfaceTextControls =
            new ConditionalWeakTable<Control, string>();

        // Контролы, текст которых программа меняет сама: значение, а не подпись из Designer.
        private static readonly ConditionalWeakTable<Control, string> s_runtimeTextControls =
            new ConditionalWeakTable<Control, string>();

        // Кэш свойства Text у предметов комбобоксов (MainForm.ComboboxItem и другие).
        private static readonly Dictionary<Type, PropertyInfo> s_itemTextProperties =
            new Dictionary<Type, PropertyInfo>();

        private static Regex s_phrasesRegex;
        private static bool s_phrasesRegexIsDirty = true;

        private static bool s_translationsAreLoaded;
        private static bool s_textIsBeingApplied;

        private static int s_loadedTranslationsCount;
        private static string s_translationLoadingError;

        /// <summary>
        /// Текущий язык интерфейса.
        /// </summary>
        public static InterfaceLanguage Language
        {
            get;
            private set;
        }

        public static bool IsEnglish
        {
            get { return Language == InterfaceLanguage.English; }
        }

        /// <summary>
        /// Число загруженных переводов (для проверки полноты файлов переводов).
        /// </summary>
        public static int LoadedTranslationsCount
        {
            get { return s_loadedTranslationsCount; }
        }

        /// <summary>
        /// Текст ошибки чтения файлов переводов, если она была.
        /// </summary>
        public static string TranslationLoadingError
        {
            get { return s_translationLoadingError; }
        }

        /// <summary>
        /// Загружает переводы и устанавливает язык из сохранённых настроек.
        /// Вызывать один раз до создания первой формы.
        /// </summary>
        public static void InitializeFromSettings()
        {
            LoadTranslationsIfNeeded();

            Language = ReadLanguageFromSettings();
        }

        /// <summary>
        /// Язык интерфейса из сохранённых настроек. Если настройка отсутствует или испорчена, русский.
        /// </summary>
        public static InterfaceLanguage ReadLanguageFromSettings()
        {
            try
            {
                string savedValue = Properties.Settings.Default.InterfaceLanguage;

                if (string.Equals(savedValue, EnglishSettingsValue, StringComparison.OrdinalIgnoreCase))
                {
                    return InterfaceLanguage.English;
                }
            }
            catch
            {
            }

            return InterfaceLanguage.Russian;
        }

        public static InterfaceLanguage ParseLanguageSettingsValue(string savedValue)
        {
            if (string.Equals(savedValue, EnglishSettingsValue, StringComparison.OrdinalIgnoreCase))
            {
                return InterfaceLanguage.English;
            }

            return InterfaceLanguage.Russian;
        }

        public static string LanguageSettingsValue(InterfaceLanguage language)
        {
            return language == InterfaceLanguage.English ? EnglishSettingsValue : RussianSettingsValue;
        }

        /// <summary>
        /// Название языка интерфейса на этом языке (для списка выбора языка).
        /// </summary>
        public static string LanguageDisplayName(InterfaceLanguage language)
        {
            return language == InterfaceLanguage.English ? "English" : "Русский";
        }

        /// <summary>
        /// Сохраняет выбранный язык интерфейса в настройки приложения.
        /// </summary>
        public static void SaveLanguageToSettings(InterfaceLanguage language)
        {
            try
            {
                Properties.Settings.Default.InterfaceLanguage = LanguageSettingsValue(language);
                Properties.Settings.Default.Save();
            }
            catch
            {
            }
        }

        /// <summary>
        /// Меняет язык интерфейса и сразу применяет его ко всем открытым формам.
        /// </summary>
        public static void SetLanguage(InterfaceLanguage language)
        {
            LoadTranslationsIfNeeded();

            if (Language == language)
            {
                return;
            }

            Language = language;

            ReapplyLanguageToOpenForms();
        }

        /// <summary>
        /// Применяет текущий язык к форме и всем её контролам, включая вложенные UserControl
        /// и колонки DataGridView. Вызывается из конструктора формы сразу после InitializeComponent().
        /// </summary>
        public static void ApplyTo(Control formOrControl)
        {
            if (formOrControl == null)
            {
                return;
            }

            LoadTranslationsIfNeeded();

            bool previousApplyingState = s_textIsBeingApplied;

            s_textIsBeingApplied = true;

            try
            {
                ApplyControlAndItsChildren(formOrControl, DeclaringTypeName(formOrControl, null));
            }
            finally
            {
                s_textIsBeingApplied = previousApplyingState;
            }
        }

        /// <summary>
        /// Возвращает текст на текущем языке и запоминает пару «русский текст - английский текст»,
        /// чтобы этот же текст переводился и в других местах программы.
        /// </summary>
        public static string Text(string russianText, string englishText)
        {
            AddTextPair(russianText, englishText);

            return IsEnglish ? englishText : russianText;
        }

        /// <summary>
        /// Переводит строку интерфейса. Если строки нет в переводах, возвращает её без изменений.
        /// </summary>
        public static string Translate(string text)
        {
            if (string.IsNullOrEmpty(text))
            {
                return text;
            }

            string canonicalRussianText = FindCanonicalRussian(text);

            if (canonicalRussianText == null)
            {
                return text;
            }

            if (IsEnglish)
            {
                string englishText;

                if (s_russianToEnglish.TryGetValue(NormalizeKey(canonicalRussianText), out englishText))
                {
                    return englishText;
                }

                return text;
            }

            if (NormalizeKey(text) == canonicalRussianText)
            {
                return text;
            }

            return canonicalRussianText;
        }

        /// <summary>
        /// Переводит текст окна сообщения. Строка переводится целиком, если она есть в переводах,
        /// иначе по частям: русские фрагменты заменяются английскими, поэтому переводятся и
        /// сообщения, в которые код вставляет пути к файлам, числа и названия потоков.
        /// </summary>
        public static string TranslateMessage(string text)
        {
            if (string.IsNullOrEmpty(text))
            {
                return text;
            }

            string directlyTranslatedText = Translate(text);

            if (!IsEnglish)
            {
                return directlyTranslatedText;
            }

            if (directlyTranslatedText != text)
            {
                return directlyTranslatedText;
            }

            Regex phrasesRegex = GetPhrasesRegex();

            if (phrasesRegex == null)
            {
                return text;
            }

            try
            {
                return phrasesRegex.Replace(text, new MatchEvaluator(ReplacePhraseMatch));
            }
            catch
            {
                return text;
            }
        }

        /// <summary>
        /// Русская форма строки. Нужна там, где текст используется как ключ, например названия
        /// приоритета процесса или текст элемента списка.
        /// </summary>
        public static string ToRussianCanonical(string text)
        {
            if (string.IsNullOrEmpty(text))
            {
                return text;
            }

            string canonicalRussianText = FindCanonicalRussian(text);

            if (canonicalRussianText == null)
            {
                return text;
            }

            return canonicalRussianText;
        }

        private static void ReapplyLanguageToOpenForms()
        {
            List<Form> openedForms = new List<Form>();

            foreach (Form form in Application.OpenForms)
            {
                openedForms.Add(form);
            }

            for (int i = 0; i < openedForms.Count; i++)
            {
                try
                {
                    ApplyTo(openedForms[i]);
                }
                catch
                {
                }
            }
        }

        private static void ApplyControlAndItsChildren(Control control, string declaringTypeName)
        {
            ApplyControlText(control, declaringTypeName);

            string childrenDeclaringTypeName =
                (control is Form || control is UserControl) ? control.GetType().Name : declaringTypeName;

            Control.ControlCollection children = control.Controls;

            for (int i = 0; i < children.Count; i++)
            {
                ApplyControlAndItsChildren(children[i], childrenDeclaringTypeName);
            }
        }

        /// <summary>
        /// Текст контрола программа меняет сама — это значение (приоритет процесса, версия, путь),
        /// а не подпись из Designer. Для таких контролов не используется «исходный текст»:
        /// переводится то, что стоит в контроле сейчас.
        /// </summary>
        public static void MarkTextAsRuntime(Control control)
        {
            if (control != null)
            {
                s_runtimeTextControls.GetValue(control, delegate(Control key) { return MarkedValue; });
            }
        }

        private static bool IsRuntimeTextControl(Control control)
        {
            string markedValue;

            return s_runtimeTextControls.TryGetValue(control, out markedValue);
        }

        private static void ApplyControlText(Control control, string declaringTypeName)
        {
            try
            {
                HookTextChangedIfNeeded(control);

                string currentText = control.Text;

                if (IsRuntimeTextControl(control))
                {
                    string translatedRuntimeText;

                    if (TryTranslateExactly(currentText, out translatedRuntimeText))
                    {
                        SetControlText(control, translatedRuntimeText);
                    }
                }
                else
                {
                    string originalText = GetOrRememberOriginalControlText(control, currentText);

                    string englishText;
                    bool translationIsFound =
                        TryGetTranslationByControlName(control, originalText, declaringTypeName, out englishText);

                    if (!translationIsFound)
                    {
                        translationIsFound = s_russianToEnglish.TryGetValue(NormalizeKey(originalText), out englishText);
                    }

                    if (translationIsFound)
                    {
                        SetControlText(control, IsEnglish ? englishText : originalText);

                        MarkControlAsInterfaceTextControl(control);
                    }
                    else
                    {
                        string canonicalRussianText = FindCanonicalRussian(currentText);

                        if (canonicalRussianText != null)
                        {
                            SetControlText(control, IsEnglish ? Translate(canonicalRussianText) : canonicalRussianText);

                            MarkControlAsInterfaceTextControl(control);
                        }
                    }
                }
            }
            catch
            {
            }

            DataGridView dataGridView = control as DataGridView;

            if (dataGridView != null)
            {
                ApplyDataGridViewColumnHeaders(dataGridView, declaringTypeName);
            }

            ComboBox comboBox = control as ComboBox;

            if (comboBox != null)
            {
                ApplyComboBoxItems(comboBox);
            }
        }

        /// <summary>
        /// Перевод по имени контрола: <имя класса>.<имя контрола>, у формы — <имя класса>.__Text.
        /// </summary>
        private static bool TryGetTranslationByControlName(
            Control control,
            string originalText,
            string declaringTypeName,
            out string englishText)
        {
            string key = (control is Form)
                ? control.GetType().Name + FormCaptionKeySuffix
                : declaringTypeName + "." + (control.Name ?? string.Empty);

            if (s_controlTexts.TryGetValue(key, out englishText))
            {
                AddTextPair(originalText, englishText);

                return true;
            }

            englishText = null;

            return false;
        }

        /// <summary>
        /// Переводит пункты ComboBox: и строки, и предметы с открытым свойством Text
        /// (например MainForm.ComboboxItem). Нужен, потому что пункты комбобоксов создаются
        /// в коде окна и не являются подписями контролов.
        /// </summary>
        private static void ApplyComboBoxItems(ComboBox comboBox)
        {
            ComboBox.ObjectCollection items = comboBox.Items;
            bool anyItemTextChanged = false;

            for (int index = 0; index < items.Count; index++)
            {
                try
                {
                    object item = items[index];

                    if (item == null)
                    {
                        continue;
                    }

                    string currentItemText = item as string;

                    if (currentItemText == null)
                    {
                        PropertyInfo textProperty = GetItemTextProperty(item.GetType());

                        if (textProperty == null || !textProperty.CanRead || !textProperty.CanWrite)
                        {
                            continue;
                        }

                        currentItemText = textProperty.GetValue(item, null) as string;

                        if (currentItemText == null)
                        {
                            continue;
                        }

                        string translatedItemText;

                        if (TryTranslateExactly(currentItemText, out translatedItemText))
                        {
                            textProperty.SetValue(item, translatedItemText, null);

                            anyItemTextChanged = true;
                        }

                        continue;
                    }

                    string translatedText;

                    if (TryTranslateExactly(currentItemText, out translatedText))
                    {
                        items[index] = translatedText;

                        anyItemTextChanged = true;
                    }
                }
                catch
                {
                }
            }

            if (anyItemTextChanged)
            {
                RefreshSelectedComboBoxText(comboBox);
            }

            comboBox.Invalidate();
        }

        /// <summary>
        /// ComboBox держит отображаемый текст выбранного пункта в кэше, поэтому после перевода
        /// пункта нужно обновить этот текст. SelectedIndex при этом не меняется, поэтому
        /// обработчики смены состояния (видео, субтитры) не срабатывают.
        /// </summary>
        private static void RefreshSelectedComboBoxText(ComboBox comboBox)
        {
            try
            {
                MethodInfo updateTextMethod = comboBox.GetType().GetMethod(
                    "UpdateText",
                    BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);

                if (updateTextMethod != null && updateTextMethod.GetParameters().Length == 0)
                {
                    updateTextMethod.Invoke(comboBox, null);
                }
            }
            catch
            {
            }
        }

        /// <summary>
        /// Перевод только по точному совпадению в таблицах (без замен по фразам).
        /// Нужен для данных в списках: шрифты, пути, имена потоков не должны переводиться частично.
        /// </summary>
        private static bool TryTranslateExactly(string text, out string translatedText)
        {
            translatedText = null;

            if (string.IsNullOrEmpty(text))
            {
                return false;
            }

            if (IsEnglish)
            {
                string englishText;

                if (s_russianToEnglish.TryGetValue(NormalizeKey(text), out englishText) && englishText != text)
                {
                    translatedText = englishText;

                    return true;
                }

                return false;
            }

            string russianText;

            if (s_englishToRussian.TryGetValue(NormalizeKey(text), out russianText) && russianText != text)
            {
                translatedText = russianText;

                return true;
            }

            return false;
        }

        private static PropertyInfo GetItemTextProperty(Type itemType)
        {
            PropertyInfo textProperty;

            if (s_itemTextProperties.TryGetValue(itemType, out textProperty))
            {
                return textProperty;
            }

            textProperty = itemType.GetProperty("Text", typeof(string));

            s_itemTextProperties[itemType] = textProperty;

            return textProperty;
        }

        private static void MarkControlAsInterfaceTextControl(Control control)
        {
            s_interfaceTextControls.GetValue(control, delegate(Control key) { return MarkedValue; });
        }

        private static bool IsInterfaceTextControl(Control control)
        {
            string markedValue;

            return s_interfaceTextControls.TryGetValue(control, out markedValue);
        }

        private static void ApplyDataGridViewColumnHeaders(DataGridView dataGridView, string declaringTypeName)
        {
            try
            {
                for (int i = 0; i < dataGridView.Columns.Count; i++)
                {
                    DataGridViewColumn column = dataGridView.Columns[i];

                    string currentHeaderText = column.HeaderText;
                    string originalHeaderText = GetOrRememberOriginalColumnText(column, currentHeaderText);

                    string englishHeaderText;
                    bool translationIsFound = s_controlTexts.TryGetValue(
                        declaringTypeName + DataGridViewColumnKeyPrefix + (column.Name ?? string.Empty),
                        out englishHeaderText);

                    if (translationIsFound)
                    {
                        AddTextPair(originalHeaderText, englishHeaderText);
                    }
                    else
                    {
                        translationIsFound =
                            s_russianToEnglish.TryGetValue(NormalizeKey(originalHeaderText), out englishHeaderText);
                    }

                    if (!translationIsFound)
                    {
                        continue;
                    }

                    string targetHeaderText = IsEnglish ? englishHeaderText : originalHeaderText;

                    if (targetHeaderText != currentHeaderText)
                    {
                        column.HeaderText = targetHeaderText;
                    }
                }
            }
            catch
            {
            }
        }

        private static void SetControlText(Control control, string text)
        {
            if (text == null || text == control.Text)
            {
                return;
            }

            control.Text = text;
        }

        private static string DeclaringTypeName(Control control, string parentDeclaringTypeName)
        {
            if (control is Form || control is UserControl)
            {
                return control.GetType().Name;
            }

            if (!string.IsNullOrEmpty(parentDeclaringTypeName))
            {
                return parentDeclaringTypeName;
            }

            return control.GetType().Name;
        }

        private static string GetOrRememberOriginalControlText(Control control, string currentText)
        {
            string originalText;

            if (s_originalControlTexts.TryGetValue(control, out originalText))
            {
                return originalText;
            }

            s_originalControlTexts.GetValue(control, delegate(Control key) { return currentText; });

            return currentText;
        }

        private static string GetOrRememberOriginalColumnText(DataGridViewColumn column, string currentHeaderText)
        {
            string originalHeaderText;

            if (s_originalColumnTexts.TryGetValue(column, out originalHeaderText))
            {
                return originalHeaderText;
            }

            s_originalColumnTexts.GetValue(column, delegate(DataGridViewColumn key) { return currentHeaderText; });

            return currentHeaderText;
        }

        /// <summary>
        /// Подписывается на изменение текста контрола, чтобы переводились и те надписи и кнопки,
        /// текст которых меняется во время работы программы.
        /// Поля ввода, списки и таблицы не переводятся: в них находятся данные, а не подписи.
        /// </summary>
        private static void HookTextChangedIfNeeded(Control control)
        {
            if (!IsTranslatableTextControl(control))
            {
                return;
            }

            string hookedMarker;

            if (s_textChangedIsHooked.TryGetValue(control, out hookedMarker))
            {
                return;
            }

            s_textChangedIsHooked.GetValue(control, delegate(Control key)
            {
                key.TextChanged += OnControlTextChanged;

                return MarkedValue;
            });
        }

        private static bool IsTranslatableTextControl(Control control)
        {
            return control is Label ||
                   control is Button ||
                   control is GroupBox ||
                   control is CheckBox ||
                   control is RadioButton ||
                   control is LinkLabel ||
                   control is Form;
        }

        private static void OnControlTextChanged(object sender, EventArgs eventArgs)
        {
            if (s_textIsBeingApplied)
            {
                return;
            }

            Control control = sender as Control;

            if (control == null)
            {
                return;
            }

            // текст контрола должен быть подписью интерфейса, а не данными (например, текстом субтитра)
            if (!IsInterfaceTextControl(control))
            {
                return;
            }

            try
            {
                string currentText = control.Text;
                string canonicalRussianText = FindCanonicalRussian(currentText);

                if (canonicalRussianText == null)
                {
                    return;
                }

                // запоминаем русскую форму текста, чтобы при смене языка вернуть именно её
                s_originalControlTexts.Remove(control);
                s_originalControlTexts.GetValue(control, delegate(Control key) { return canonicalRussianText; });

                SetControlText(control, IsEnglish ? Translate(canonicalRussianText) : canonicalRussianText);
            }
            catch
            {
            }
        }

        private static string FindCanonicalRussian(string text)
        {
            if (string.IsNullOrEmpty(text))
            {
                return null;
            }

            string normalizedKey = NormalizeKey(text);

            if (normalizedKey.Length == 0)
            {
                return null;
            }

            if (s_russianToEnglish.ContainsKey(normalizedKey))
            {
                return normalizedKey;
            }

            string russianText;

            if (s_englishToRussian.TryGetValue(normalizedKey, out russianText))
            {
                return russianText;
            }

            return null;
        }

        private static string ReplacePhraseMatch(Match match)
        {
            string englishText;

            if (s_russianToEnglish.TryGetValue(match.Value, out englishText))
            {
                return englishText;
            }

            return match.Value;
        }

        private static Regex GetPhrasesRegex()
        {
            if (!s_phrasesRegexIsDirty && s_phrasesRegex != null)
            {
                return s_phrasesRegex;
            }

            s_phrasesRegexIsDirty = false;

            try
            {
                List<string> phrases = new List<string>();

                foreach (KeyValuePair<string, string> pair in s_russianToEnglish)
                {
                    string phrase = pair.Key;

                    if (phrase.Length < 4)
                    {
                        continue;
                    }

                    if (!ContainsCyrillicCharacter(phrase))
                    {
                        continue;
                    }

                    phrases.Add(phrase);
                }

                if (phrases.Count == 0)
                {
                    s_phrasesRegex = null;

                    return null;
                }

                // сначала подставляются самые длинные фрагменты, иначе более короткая запись
                // перехватит часть более длинной и перевод соберётся из кусков
                phrases.Sort(delegate(string left, string right)
                {
                    return right.Length.CompareTo(left.Length);
                });

                StringBuilder pattern = new StringBuilder();

                for (int i = 0; i < phrases.Count; i++)
                {
                    if (i > 0)
                    {
                        pattern.Append('|');
                    }

                    pattern.Append(BuildPhrasePattern(phrases[i]));
                }

                s_phrasesRegex = new Regex(pattern.ToString(), RegexOptions.CultureInvariant);

                return s_phrasesRegex;
            }
            catch
            {
                s_phrasesRegex = null;

                return null;
            }
        }

        private static string BuildPhrasePattern(string phrase)
        {
            string escapedPhrase = Regex.Escape(phrase);

            // граница слова нужна только там, где фрагмент начинается и заканчивается словом,
            // иначе он будет рвать слова внутри путей к файлам и названий потоков
            if (IsWordCharacter(phrase[0]))
            {
                escapedPhrase = @"\b" + escapedPhrase;
            }

            if (IsWordCharacter(phrase[phrase.Length - 1]))
            {
                escapedPhrase = escapedPhrase + @"\b";
            }

            return escapedPhrase;
        }

        private static bool IsWordCharacter(char character)
        {
            return char.IsLetterOrDigit(character) || character == '_';
        }

        private static bool ContainsCyrillicCharacter(string text)
        {
            for (int i = 0; i < text.Length; i++)
            {
                if (text[i] >= '\u0400' && text[i] <= '\u04FF')
                {
                    return true;
                }
            }

            return false;
        }

        private static void AddTextPair(string russianText, string englishText)
        {
            if (string.IsNullOrEmpty(russianText) || string.IsNullOrEmpty(englishText))
            {
                return;
            }

            string normalizedRussianKey = NormalizeKey(russianText);
            string normalizedEnglishKey = NormalizeKey(englishText);

            if (normalizedRussianKey.Length == 0 || normalizedEnglishKey.Length == 0)
            {
                return;
            }

            if (!s_russianToEnglish.ContainsKey(normalizedRussianKey))
            {
                s_russianToEnglish[normalizedRussianKey] = NormalizeValue(englishText);

                s_loadedTranslationsCount++;
                s_phrasesRegexIsDirty = true;
            }

            if (!s_englishToRussian.ContainsKey(normalizedEnglishKey))
            {
                s_englishToRussian[normalizedEnglishKey] = NormalizeValue(russianText);
            }
        }

        private static void LoadTranslationsIfNeeded()
        {
            if (s_translationsAreLoaded)
            {
                return;
            }

            s_translationsAreLoaded = true;

            try
            {
                Assembly assembly = typeof(Loc).Assembly;

                foreach (string resourceName in assembly.GetManifestResourceNames())
                {
                    if (resourceName.IndexOf(TranslationFileSuffix, StringComparison.OrdinalIgnoreCase) < 0)
                    {
                        continue;
                    }

                    using (Stream resourceStream = assembly.GetManifestResourceStream(resourceName))
                    {
                        if (resourceStream == null)
                        {
                            continue;
                        }

                        using (StreamReader reader = new StreamReader(resourceStream, Encoding.UTF8))
                        {
                            LoadTranslationFile(reader);
                        }
                    }
                }

                s_phrasesRegexIsDirty = true;
            }
            catch (Exception exception)
            {
                s_translationLoadingError = exception.Message;
            }
        }

        private static void LoadTranslationFile(TextReader reader)
        {
            string fileKind = TextsFileKind;

            string line = reader.ReadLine();

            while (line != null)
            {
                string trimmedLine = line.Trim();

                if (trimmedLine.Length == 0)
                {
                    line = reader.ReadLine();

                    continue;
                }

                if (trimmedLine[0] == '#')
                {
                    if (trimmedLine.StartsWith(KindDirectivePrefix))
                    {
                        fileKind = trimmedLine.Substring(KindDirectivePrefix.Length).Trim();
                    }

                    line = reader.ReadLine();

                    continue;
                }

                int tabulatorPosition = line.IndexOf('\t');

                if (tabulatorPosition > 0)
                {
                    string key = UnescapeFileText(line.Substring(0, tabulatorPosition));
                    string value = UnescapeFileText(line.Substring(tabulatorPosition + 1));

                    if (fileKind == ControlsFileKind)
                    {
                        AddControlTranslation(key, value);
                    }
                    else
                    {
                        AddTextPair(key, value);
                    }
                }

                line = reader.ReadLine();
            }
        }

        private static void AddControlTranslation(string key, string englishText)
        {
            if (string.IsNullOrEmpty(key) || string.IsNullOrEmpty(englishText))
            {
                return;
            }

            string trimmedKey = key.Trim();
            string normalizedEnglishText = NormalizeValue(englishText);

            if (trimmedKey.Length == 0 || normalizedEnglishText.Length == 0)
            {
                return;
            }

            s_controlTexts[trimmedKey] = normalizedEnglishText;

            s_loadedTranslationsCount++;
        }

        private static string NormalizeKey(string text)
        {
            if (text == null)
            {
                return string.Empty;
            }

            return NormalizeValue(text).Trim();
        }

        private static string NormalizeValue(string text)
        {
            if (text == null)
            {
                return string.Empty;
            }

            return text.Replace("\r\n", "\n").Replace('\r', '\n');
        }

        private static string UnescapeFileText(string text)
        {
            if (text.IndexOf('\\') < 0)
            {
                return text;
            }

            StringBuilder result = new StringBuilder(text.Length);

            for (int i = 0; i < text.Length; i++)
            {
                char currentCharacter = text[i];

                if (currentCharacter == '\\' && i + 1 < text.Length)
                {
                    char nextCharacter = text[i + 1];

                    if (nextCharacter == 'n')
                    {
                        result.Append('\n');
                        i++;

                        continue;
                    }

                    if (nextCharacter == 'r')
                    {
                        result.Append('\r');
                        i++;

                        continue;
                    }

                    if (nextCharacter == 't')
                    {
                        result.Append('\t');
                        i++;

                        continue;
                    }

                    if (nextCharacter == '\\')
                    {
                        result.Append('\\');
                        i++;

                        continue;
                    }
                }

                result.Append(currentCharacter);
            }

            return result.ToString();
        }
    }

    /// <summary>
    /// Замена System.Windows.Forms.MessageBox.Show, которая переводит текст окна сообщения
    /// на выбранный язык интерфейса. В файлах форм используется так:
    /// using MessageBox = BilingualSubtitler.LocalizedMessageBox;
    /// </summary>
    internal static class LocalizedMessageBox
    {
        public static DialogResult Show(string text)
        {
            return MessageBox.Show(Loc.TranslateMessage(text));
        }

        public static DialogResult Show(string text, string caption)
        {
            return MessageBox.Show(Loc.TranslateMessage(text), Loc.Translate(caption));
        }

        public static DialogResult Show(string text, string caption, MessageBoxButtons buttons)
        {
            return MessageBox.Show(Loc.TranslateMessage(text), Loc.Translate(caption), buttons);
        }

        public static DialogResult Show(
            string text,
            string caption,
            MessageBoxButtons buttons,
            MessageBoxIcon icon)
        {
            return MessageBox.Show(
                Loc.TranslateMessage(text),
                Loc.Translate(caption),
                buttons,
                icon);
        }

        public static DialogResult Show(
            string text,
            string caption,
            MessageBoxButtons buttons,
            MessageBoxIcon icon,
            MessageBoxDefaultButton defaultButton)
        {
            return MessageBox.Show(
                Loc.TranslateMessage(text),
                Loc.Translate(caption),
                buttons,
                icon,
                defaultButton);
        }

        public static DialogResult Show(IWin32Window owner, string text)
        {
            return MessageBox.Show(owner, Loc.TranslateMessage(text));
        }

        public static DialogResult Show(IWin32Window owner, string text, string caption)
        {
            return MessageBox.Show(owner, Loc.TranslateMessage(text), Loc.Translate(caption));
        }

        public static DialogResult Show(
            IWin32Window owner,
            string text,
            string caption,
            MessageBoxButtons buttons)
        {
            return MessageBox.Show(
                owner,
                Loc.TranslateMessage(text),
                Loc.Translate(caption),
                buttons);
        }

        public static DialogResult Show(
            IWin32Window owner,
            string text,
            string caption,
            MessageBoxButtons buttons,
            MessageBoxIcon icon)
        {
            return MessageBox.Show(
                owner,
                Loc.TranslateMessage(text),
                Loc.Translate(caption),
                buttons,
                icon);
        }

        public static DialogResult Show(
            IWin32Window owner,
            string text,
            string caption,
            MessageBoxButtons buttons,
            MessageBoxIcon icon,
            MessageBoxDefaultButton defaultButton)
        {
            return MessageBox.Show(
                owner,
                Loc.TranslateMessage(text),
                Loc.Translate(caption),
                buttons,
                icon,
                defaultButton);
        }
    }
}
