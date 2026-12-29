# Google Calendar Setup

To let the widget read your upcoming events (including secondary calendars such as **Samsung Calendar** synced to Google) and create new ones, you need a local `credentials.json` file from Google Cloud Console.

## Step-by-Step Guide

1. Open [Google Cloud Console](https://console.cloud.google.com/) and sign in with your Google account.
2. Create a new project (for example, `Desktop Widgets`).
3. Go to **APIs & Services → Library**, search for **Google Calendar API**, and click **Enable**.
4. Go to **APIs & Services → OAuth consent screen** (or **Google Auth Platform → Audience / Branding**):
   - Select **External** and fill in the required fields (app name and your email).
   - **Important!** Under **Test users**, click **Add users** and add **your Google email address** — otherwise sign-in will fail with error **403 `access_denied`**.
5. Go to **APIs & Services → Credentials** → **Create Credentials → OAuth client ID**:
   - Application type: **Desktop app**.
   - Click **Create** and **Download JSON**.
6. Rename the downloaded file to **`credentials.json`** and either:
   - place it into `%AppData%\DesktopWidgets\credentials.json`, **or**
   - click **Connect Google Calendar** directly inside the widget and pick the downloaded JSON file — the app copies it automatically and opens your browser to sign in.
7. After signing in, open **Settings** from the system tray and check the calendars you want to display (e.g., Personal, Work, or Samsung-synced calendars).

> Your OAuth refresh token is stored locally only in `%AppData%\DesktopWidgets\GoogleCalendarToken`.
