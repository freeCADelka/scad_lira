[English](README.md) | **Русский**

# SCAD LIRA · Structural Engineering Toolbox

Флагман freeCADelka: два самостоятельных приложения на C#/.NET Framework для Windows x64.
Лицензия оригинальных материалов — Apache-2.0. Инженерная верификация не завершена.

| Приложение | Текущая версия | Назначение |
|---|---|---|
| [Model Converter](tools/converter/) | Preview 0.1.0 | Обмен поддерживаемыми статическими TXT-моделями SCAD/LIRA, аудит явных нагрузок |
| [Smart Mesher](tools/smart-mesher/) | Preview 0.14.0 | Четырёхузловые сетки перекрытий, связанные модели, адаптивное уточнение по моментам |

![Converter](tools/converter/desktop.png)
![Smart Mesher](tools/smart-mesher/desktop.png)

[Скачать Preview](https://github.com/freeCADelka/scad_lira/releases) · [Установка](docs/installation.md)
· [Формат обмена](docs/format.md) · [План развития](ROADMAP.md) · [Лицензирование](docs/licensing.md).
Для запуска нужен .NET Framework 4.8; для COM-интеграций — отдельная лицензированная ЛИРА-САПР 2024.

Конвертер сохраняет только поддерживаемые записи статического обменного профиля. Нативные SPR/LIR/SPF
не являются общим форматом входа. Прямой импорт в SCAD требует отдельной проверки. Smart Mesher
показывает качество, связность, опоры и сравнение результатов; это не подтверждение расчётной методики.
Независимо проверяйте единицы, направления, нагрузки, закрепления, допущения и результаты решателя.

Сборка: `tools\converter\build.cmd`, `tools\smart-mesher\build.cmd`.
Тесты: те же команды с `test`. Используется штатный C# compiler, без NuGet-пакетов.
Существующие инженерные реализации не заменялись Python-шаблоном.

[Участие](CONTRIBUTING.md) · [Безопасность](SECURITY.md) · [Работа с Codex](docs/ai-assisted-development.md)
· [Ручная проверка интеграций](docs/manual-integration.md). Предлагайте обезличенные воспроизводимые
примеры через Issues. Не публикуйте рабочие проекты или закрытые нормативные документы.

freeCADelka не заявляет официальной связи с FreeCAD, SCAD, ЛИРА-САПР, Autodesk и другими вендорами.
