# my-vibe-drums

Тренажёр для электронной установки NUX DM-310: ноты, метроном, оценка ударов. В разработке, план лежит в `openspec/changes/add-drum-trainer-mvp/`.

Нужен .NET SDK 11.

```sh
dotnet test                              # все тесты, установка не нужна
dotnet run --project src/Drums.Tui -- devices   # список MIDI-устройств
dotnet run --project src/Drums.Tui -- monitor   # входящие события, Esc - выход
dotnet run --project src/Drums.Tui              # меню: уроки, метроном, настройка установки, калибровка, фильтр, монитор
```

Свои уроки кладите в `~/DrumTrainer/lessons/`, формат описан в [docs/lesson-format.md](docs/lesson-format.md).
