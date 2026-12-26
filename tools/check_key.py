"""Спрашивает у Google, годится ли ключ из GOOGLE_CLIENT_ID и GOOGLE_CLIENT_SECRET для входа по коду. Запускается в GitHub Actions.
Ни ключ, ни ответы Google не печатаются: журнал сборки открыт всем. Видно только название ошибки.
"""
import json
import os
import sys
import urllib.error
import urllib.parse
import urllib.request


def ask(address, **fields):
    try:
        with urllib.request.urlopen(address, urllib.parse.urlencode(fields).encode(), timeout=30) as response:
            return json.load(response)
    except urllib.error.HTTPError as error:
        return json.load(error)


def finish(kind, text):
    print(f"::{kind} title=Ключ Google::{text}")
    sys.exit(kind == "error")


client = os.environ.get("GOOGLE_CLIENT_ID", "")
secret = os.environ.get("GOOGLE_CLIENT_SECRET", "")
if not client and not secret:
    finish("notice", "Ключа нет: приложение соберётся, но войти в аккаунт в нём нельзя")
if not client or not secret:
    finish("error", "Нет секрета " + ("GOOGLE_CLIENT_SECRET" if client else "GOOGLE_CLIENT_ID"))
for name, value in ("GOOGLE_CLIENT_ID", client), ("GOOGLE_CLIENT_SECRET", secret):
    if value != value.strip() or " " in value or '"' in value:
        finish("error", f"В {name} есть лишний пробел, перевод строки или кавычка")

code = ask("https://oauth2.googleapis.com/device/code", client_id=client, scope="https://www.googleapis.com/auth/youtube")
if "device_code" not in code:
    error = code.get("error") or code.get("error_code")
    finish("error", f"Google не принял GOOGLE_CLIENT_ID: {error}. " + {
        "invalid_client": "Такого ключа нет, или его тип не «TVs and Limited Input devices»",
        "unauthorized_client": "Тип ключа должен быть «TVs and Limited Input devices»",
    }.get(error, "Причину ищите в Google Cloud"))
# Кода никто не вводил, поэтому правильный ответ здесь — «ещё ждём». Неверный секрет Google отвергнет раньше.
error = ask("https://oauth2.googleapis.com/token", client_id=client, client_secret=secret, device_code=code["device_code"],
            grant_type="urn:ietf:params:oauth:grant-type:device_code").get("error")
if error != "authorization_pending":
    finish("error", f"Google не принял GOOGLE_CLIENT_SECRET: {error}")
finish("notice", "Google принял ключ: вход по коду должен работать")
