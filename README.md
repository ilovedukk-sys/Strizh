# Стриж

Неофициальный клиент YouTube для Windows Phone 8.1. С YouTube и Google не связан.

Своего сервера у приложения нет. Система телефона не знает нынешних сертификатов Google, поэтому все соединения идут через
[Golub.Tls](https://github.com/ilovedukk-sys/Golub/tree/main/src/Golub.Tls) из соседнего проекта «[Голубь](https://github.com/ilovedukk-sys/Golub)».

## Как поставить

1. Скачайте `Strizh-….appx` из [Releases](https://github.com/ilovedukk-sys/Strizh/releases). Что нового в версиях — в [CHANGELOG.md](CHANGELOG.md).
2. Телефон должен быть разблокирован, как и для «Голубя»: [порядок описан здесь](https://github.com/ilovedukk-sys/Golub#приложение-для-телефона).
3. Если на телефоне ещё нет пакета Visual C++, сначала поставьте его: `Microsoft.VCLibs…appx` лежит там же.
4. Поставьте `Strizh-….appx`. Новая версия ставится поверх прежней, вход и история остаются.

Промежуточные сборки — в [Actions](https://github.com/ilovedukk-sys/Strizh/actions/workflows/build.yml): последний запуск → внизу страницы файл
`strizh-phone`. Для них нужно войти в GitHub.

## Что умеет

- **Главная** — персональная лента YouTube. Она складывается по просмотрам в приложении, а сразу после входа в аккаунт — из похожих на понравившееся.
- **Поиск** с подсказками: видео, каналы, плейлисты.
- **Видео** до 720p. Качество подбирается по скорости сети или выбирается вручную. Перемотка ползунком и двойным нажатием на кадр слева и справа,
  лёжа ещё и кнопками ±10 секунд; двойное нажатие посередине открывает на весь экран. Субтитры, в том числе автоматические и с переводом на язык телефона.
- **Под видео** — описание, похожие и комментарии с ответами.
- **Каналы и плейлисты.**
- **С аккаунтом Google:** новые видео подписок, отметки «нравится» и «не нравится», понравившиеся видео и свои плейлисты.
- **На телефоне:** история с местом, на котором вы остановились, и список «посмотреть позже». Аккаунт для них не нужен.
- **Настройки:** русский или английский язык, качество, история, что сообщать YouTube, [свой ключ Google](https://ilovedukk-sys.github.io/Strizh/key.html).

Пока нет: эфиров и звука в фоне.

## Если что-то не работает

Напишите в [Issues](https://github.com/ilovedukk-sys/Strizh/issues): модель телефона, ссылку на видео и что написано на экране.

Если телефон не примет видео или звук, приложение само попробует другие виды потока и допишет на вкладке «качество» строку «телефон не
принял». Пришлите снимок этой вкладки: по нему видно почти всё.

## Ключ Google

Пользователю он не нужен: есть встроенный. Как завести свой и вписать его в настройках, рассказано [здесь](https://ilovedukk-sys.github.io/Strizh/key.html).
Дальше — о ключе, который вшивается при сборке.

Нужен только для входа в аккаунт. Проект создаётся один раз в [Google Cloud](https://console.cloud.google.com/):

1. Включите YouTube Data API v3.
2. На странице Audience выберите External, на странице Branding заполните:
   - App name, User support email и Developer contact information;
   - Application home page: `https://ilovedukk-sys.github.io/Strizh/`;
   - Application privacy policy link: `https://ilovedukk-sys.github.io/Strizh/privacy.html`;
   - Authorized domains: `ilovedukk-sys.github.io`.

   Без них кнопка «Publish app» на странице Audience не нажимается. Нажмите её: статус должен стать «In production». В режиме Testing входить
   могут только вписанные в Test users, и вход у них пропадает через 7 дней. Обе страницы лежат в [docs](docs), их показывает GitHub Pages.
3. Создайте OAuth-ключ типа «TVs and Limited Input devices».
4. Положите его в секреты репозитория (Settings → Secrets and variables → Actions) под именами `GOOGLE_CLIENT_ID` и `GOOGLE_CLIENT_SECRET`.

Правильный ли он, проверяет сама сборка: в Actions есть задание «Ключ Google».

Ключ вшивается в пакет, и достать его может любой, у кого пакет есть. К вашему аккаунту он доступа не даёт, но дневной лимит
запросов у всех, кто пользуется сборкой, общий.

Пока Google не проверил приложение, он пускает в него не больше 100 новых человек за всё время проекта и
[сбросить этот счётчик нельзя](https://support.google.com/cloud/answer/15549945). Остальным поможет свой ключ. Почту из поля User support email Google показывает каждому, кто
входит.

## Что приложение сообщает YouTube

Номер своего сеанса, запросы и какие части видео показаны на экране (последнее можно выключить в настройках). По ним YouTube подбирает ленту. Сеанс не связан с аккаунтом Google: в историю
аккаунта просмотры не попадают. Сеанс и вход хранятся на телефоне зашифрованными.

## Сборка и тесты

Golub.Tls подключена подмодулем `golub`, поэтому клонировать нужно вместе с ним:

```bash
git clone --recurse-submodules https://github.com/ilovedukk-sys/Strizh.git
```

Тесты, нужен .NET SDK 10:

```bash
dotnet test --project tests/Strizh.Tests
```

Проверка на настоящем YouTube:

```bash
dotnet build tests/Strizh.Tests && STRIZH_LIVE=1 tests/Strizh.Tests/bin/Debug/net10.0/Strizh.Tests -class Strizh.Tests.LiveTests -showLiveOutput
```

Приложение собирается только в Windows с Python 3 и инструментами Windows Phone 8.1. Их ставит от имени администратора первая команда (загрузка 7 ГБ),
приложение собирает вторая:

```bash
powershell -ExecutionPolicy Bypass -File golub/tools/phone/install.ps1
```

```bash
powershell -ExecutionPolicy Bypass -File tools/build.ps1
```

Перейти на новую версию Golub.Tls: `git submodule update --remote golub`, затем тесты и коммит.

План и то, что выяснено о YouTube, — в [PLAN.md](PLAN.md). Лицензии сторонних частей лежат в `THIRD-PARTY.txt` внутри пакета приложения.
