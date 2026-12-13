# PitchTune

Lettore audio/video (Windows e Linux) che corregge il diapason in tempo reale con granularità di 0,1 Hz.
La modalità predefinita è il **varispeed** (solo ricampionamento, nessun artefatto); per cambiare la velocità senza toccare
l'intonazione c'è la modalità **Rubber Band** (time-stretch di alta qualità).

## Avvio

| | |
|---|---|
| Linux | serve `libmpv` (`sudo apt install libmpv2`); `dist/linux/PitchTune [file o cartella …]` |
| Windows | copia `mpv-2.dll` (build di libmpv **con Rubber Band**) accanto a `PitchTune.exe` |
| Esportazione e stima | l'esportazione richiede **ffmpeg** (nel PATH o accanto al programma); la stima del diapason no |

Pacchetti autonomi (senza .NET installato):

```bash
dotnet publish src/PitchTune.App -c Release -r linux-x64 --self-contained -o dist/linux
dotnet publish src/PitchTune.App -c Release -r win-x64   --self-contained -o dist/windows
```

## Uso

- **Diapason registrazione / mio strumento**: in Hz, passo 0,1. Cent e variazione di tempo sono sempre visibili. Il valore della
  registrazione si ricorda per ogni file (chiave sul contenuto: vale anche se il file viene spostato o rinominato).
- **Stima automatica**: analizza il brano e propone il diapason della registrazione; "Usa" lo applica. Se l'affidabilità è bassa
  (poca musica intonata, strumenti non temperati) lo dice e non propone nulla.
- **Velocità** (25–200 %): solo in modalità Rubber Band; l'intonazione resta corretta.
- **Loop A–B**, **playlist** (file, cartelle, trascinamento, casuale/ripeti, `.m3u`), **Esporta copia corretta…** (mp3, m4a, flac, wav,
  ogg, opus, mp4, mkv; per i video anche le immagini seguono la nuova velocità).

| Tasto | Azione |
|---|---|
| ↑ / ↓ | diapason registrazione ±1 Hz (con Shift ±0,1 Hz) |
| Backspace | audio originale (alterna con il valore impostato) |
| Spazio | play / pausa |
| ← / → | ±5 secondi |
| − / + / 0 | velocità ∓/± 5 % (Shift 1 %) / 100 % |
| A / B / L | imposta inizio loop / fine loop / annulla loop |
| PagSu / PagGiù | brano precedente / successivo |

## Note tecniche

- Il motore è libmpv (render API OpenGL per il video). `speed` + `audio-pitch-correction=no` = varispeed; il filtro nativo
  `rubberband` (motore finer / R3) per "Mantieni tempo" e per la velocità libera.
- **Click**: i cambi live di `speed` sono continui finché restano entro ±1 % (≈ ±4,4 Hz su 440) del punto in cui mpv ha configurato
  il ricampionatore; l'app lo prepara in apertura. Un singolo salto oltre quel margine ricostruisce il ricampionatore e lascia un
  tick di circa −40 dBFS (vedi `PlayerEngine`). Passare tra varispeed e Rubber Band a metà brano fa click: farlo in pausa.
- Test: `dotnet test` (richiede mpv e ffmpeg; i test sul suono live usano un sink virtuale PipeWire/PulseAudio e si saltano se manca).
