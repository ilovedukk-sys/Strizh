# Стриж

Неофициальный клиент YouTube для Windows Phone 8.1. С YouTube и Google не связан. Сейчас это **проба**.

Своего сервера у приложения нет. Система телефона не знает нынешних сертификатов Google, поэтому все соединения идут через
[Golub.Tls](https://github.com/ilovedukk-sys/Golub/tree/main/src/Golub.Tls) из соседнего проекта «[Голубь](https://github.com/ilovedukk-sys/Golub)».

## Как поставить

1. [Actions](https://github.com/ilovedukk-sys/Strizh/actions/workflows/build.yml) → последний запуск → внизу страницы, в разделе Artifacts, файл `strizh-phone`. Нужно войти в GitHub. Внутри `Strizh.appx` и пакет Visual C++ (`Microsoft.VCLibs…appx`).
2. Телефон должен быть разблокирован, как и для «Голубя»: [порядок описан здесь](https://github.com/ilovedukk-sys/Golub#приложение-для-телефона).
3. Поставьте сначала пакет Visual C++, если его на телефоне ещё нет, потом `Strizh.appx`. Новая сборка ставится поверх прежней.

## Что умеет

- **Главная** — персональная лента YouTube. Она складывается по просмотрам в приложении, а сразу после входа в аккаунт — из похожих на понравившееся.
- **Поиск** с подсказками: видео, каналы, плейлисты.
- **Видео** до 720p с перемоткой, лёжа — во весь экран. Под ним описание, похожие и комментарии с ответами.
- **Каналы и плейлисты.**
- **С аккаунтом Google:** подписки, отметки «нравится» и «не нравится», понравившиеся видео и свои плейлисты.

Пока нет: эфиров, звука в фоне, субтитров, истории просмотров на телефоне.

## Что проверить в пробе 2

| № | Что сделать | Всё хорошо, если |
|---|---|---|
| 1 | Открыть видео, вкладка «качество»: 480p на 10 минут, потом 720p | «остановок 0». Снимок этой вкладки очень поможет |
| 2 | Вкладки «похожие» и «комментарии», нажать «ответы» | Списки загружаются и прокручиваются плавно |
| 3 | Нажать на имя канала под видео | Открываются его видео и плейлисты |
| 4 | В поиске набрать несколько букв | Появляются подсказки, нажатие на подсказку ищет |
| 5 | Кнопка «назад» из видео | Список остаётся на том же месте |
| 6 | Вкладка «моё» → «войти» (нужна сборка с ключом Google) | Появляются подписки, плейлисты и отметки под видео |

Если телефон не примет видео или звук, приложение само попробует другие виды потока и допишет на вкладке «качество» строку «телефон не
принял». Она важнее всего остального.

## Ключ Google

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

## Что приложение сообщает YouTube

Номер своего сеанса, запросы и какие части видео показаны на экране. По ним YouTube подбирает ленту. Сеанс не связан с аккаунтом Google: в историю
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
