# Настройка Google Календаря

Чтобы виджет мог читать события (включая синхронизируемые через **Samsung Календарь**) и создавать новые, нужен локальный файл `credentials.json` из Google Cloud Console.

## Пошаговая инструкция

1. Откройте [Google Cloud Console](https://console.cloud.google.com/) и войдите в свой Google-аккаунт.
2. Создайте новый проект (например, `Desktop Widgets`).
3. Перейдите в **APIs & Services → Library**, найдите **Google Calendar API** и нажмите **Enable**.
4. Перейдите в **APIs & Services → OAuth consent screen** (или **Google Auth Platform → Audience / Branding**):
   - Выберите тип **External** и заполните обязательные поля (название приложения, ваш email).
   - **Обязательно!** В разделе **Test users** нажмите **Add users** и добавьте **свой Google email** — иначе при входе появится ошибка **403 `access_denied`**.
5. Перейдите в **APIs & Services → Credentials** → **Create Credentials → OAuth client ID**:
   - Application type: **Desktop app**.
   - Нажмите **Create** и скачайте JSON-файл (**Download JSON**).
6. Переименуйте скачанный файл в **`credentials.json`** и:
   - либо положите его в `%AppData%\DesktopWidgets\credentials.json`,
   - либо нажмите **«Подключить Google Календарь»** прямо в виджете и выберите скачанный JSON-файл — приложение само скопирует его и откроет браузер для входа.
7. После входа откройте **Настройки** (из трея) и отметьте галочками нужные календари (если используете несколько календарей, например Samsung / Рабочий / Личный).

> Refresh-токен хранится только локально в `%AppData%\DesktopWidgets\GoogleCalendarToken`.
