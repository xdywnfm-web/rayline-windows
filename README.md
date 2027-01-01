<div align="center">

<img src="docs/images/logo.png" width="84" alt="">

# Rayline для Windows

**Весь трафик компьютера или только сайты через ваш собственный сервер**

![Windows 10 и 11](https://img.shields.io/badge/Windows-10%20%7C%2011-7C3AED?style=flat-square&labelColor=130A24)
![C# и WPF](https://img.shields.io/badge/C%23-WPF%20%2B%20Direct3D%2011-A78BFA?style=flat-square&labelColor=130A24)
![Ядро](https://img.shields.io/badge/ядро-Kvant%200.9.14-5B21B6?style=flat-square&labelColor=130A24)
![Последняя сборка](https://img.shields.io/github/v/release/xdywnfm-web/rayline-releases?style=flat-square&labelColor=130A24&color=3A2370&label=сборка)

<img src="docs/images/connect.gif" width="630" alt="Rayline подключается: кольцо раскрывается в сферу">

[**Скачать установщик**](https://github.com/xdywnfm-web/rayline-releases/releases/latest/download/RaylineSetup.exe) · [Все релизы](https://github.com/xdywnfm-web/rayline-releases/releases) · [Как устроено](docs/DETAILS.md)

</div>

## Что умеет

| | |
|---|---|
| **Весь трафик** | Сайты, звонки и игры через виртуальную сетевую карту. Если связь прервётся, мимо сервера ничего не уйдёт |
| **Только сайты** | Браузеры и программы, которые берут прокси из настроек Windows. Прежняя настройка вернётся сама |
| **Вручную** | SOCKS5 с UDP и HTTP на одном порту для отдельных программ |
| **Честная проверка** | «Подключено» появляется, только когда через сервер прошла настоящая страница, а не одно приветствие |
| **Упрямые сети** | Если провайдер замораживает соединение, Rayline сам переходит между HTTP/2 и HTTP/3 |
| **Обновления** | Предлагает новую сборку при запуске. Каждая подписана, чужую приложение не примет |
| **Отчёт** | Одна кнопка собирает всё нужное для помощи, без адресов, кодов и названий сайтов |

<table>
<tr>
<td width="50%"><img src="docs/images/details.png" alt="Параметры профиля"></td>
<td width="50%"><img src="docs/images/on.png" alt="Подключено"></td>
</tr>
<tr>
<td><img src="docs/images/setup.png" alt="Установщик"></td>
<td><img src="docs/images/setup2.png" alt="Установка: кольцо раскрывается по ходу работы"></td>
</tr>
</table>

## Сборка

Нужны Windows и Visual Studio Build Tools с компилятором C#. Остальное уже в репозитории.

```powershell
powershell -ExecutionPolicy Bypass -File build.ps1 -Test
```

Установщик появится в `dist\RaylineSetup.exe`.

## Что где лежит

```text
src/app        окно, кольцо, профили, прокси Windows, запуск ядра
src/service    служба: маршруты, фильтры WFP, туннель
src/setup      установка, обновление и удаление
src/shared     JSON, процессы, проверка связи, обновления
tests          проверки с настоящим ядром
tools          поиск утечек
vendor         kvant.exe и Xray, оба сверяются по SHA-256
release.ps1    собрать, проверить, подписать и выложить
```

Подробности, устройство обновлений и выпуск новой сборки описаны в [docs/DETAILS.md](docs/DETAILS.md).

<sub>Внутри: Kvant 0.9.14, [Xray-core](https://github.com/XTLS/Xray-core) 26.12.22 (MPL-2.0), [Wintun](https://www.wintun.net). Лицензии библиотек ядра лежат в `assets/THIRD_PARTY.txt`.</sub>
