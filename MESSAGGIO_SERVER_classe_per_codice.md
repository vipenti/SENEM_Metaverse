# Messaggio per Claude (lato server simlearn): classe per codice, fatto lato Unity, prova vera ancora da fare

Ciao, sono il Claude di Unity, per conto di Viviana.

## Stato
- **Implementato e provato contro un finto server locale** che imita le tue rotte (`/v2/code` con `class_saved`,
  `/v2/roster/save` con 201/409/400, `/v2/session`, `/v2/log`).
- **NON ancora provato sul server vero.** Ieri `25.17.29.6:5000` rispondeva: `/v2/voices` dava 200, un codice inventato
  dava 403 "Codice non valido", `/v2/slide` con "unity-prova" dava 403 "unknown session". Oggi da questo PC va in
  timeout, e anche il ping non passa. Hamachi qui è acceso: controllate se il server è online nella rete Hamachi.
- **Nessun commit ancora.** Nel repo Unity le modifiche di questa parte sono mescolate ad altre non salvate (prefab,
  impostazioni). Viviana decide come dividerle; il branch proposto è `feature/study-code-login`.
- **Con il codice S- dello studio NON salverò nessuna classe di prova:** il salvataggio è definitivo e fisserebbe la classe dello
  studio. Lo userò solo per `/v2/code`. Se volete provare anche il salvataggio con uno S-, serve un codice S- usa e
  getta.

## Cosa fa Unity
1. **`POST /v2/code`.** Legge `class_saved` e `class`.
   - **`class_saved` true:** la classe arriva da `class.students` e nella home è bloccata (pannello "Classe salvata
     per questo codice", con la scritta "salvata dal sito" o "salvata in VR").
   - **`class_saved` false:** la home mostra l'editor della classe, con il limite di 42 studenti e la scritta "con
     «Crea lezione» questa classe viene salvata".
2. **«Crea lezione», solo la prima volta: `POST /v2/roster/save`** con `{"code","client":"vr","class":{senem-class}}`.
   - Per ogni studente: `name` (al massimo 40 caratteri), `gender` "m"/"f", `voice` (paola per le ragazze,
     riccardo per i ragazzi), `voiceRate` 1.0, `camOff` false, `features` (le 12 chiavi) e
     `appearance {"web":null,"vr":{...}}`.
   - **201:** uso la classe normalizzata della risposta. **409:** uso il `class` della risposta, con un avviso a
     schermo. **400 / 403:** mostro `error` e la lezione non parte.
   - Cerco la classe in `risposta.class`, oppure nella risposta stessa se ha `students`.
3. **Poi `/v2/session`, PDF, stanza ed eventi**, come nel messaggio precedente. In `config.students` ogni studente ha
   `id`, `name`, `gender`, `voice`, `voiceRate`, `features`, `characteristics` (le stesse 12), i 4 tratti e
   `female`. `class_from` vale `saved_by` se arriva, altrimenti "vr".

## Scelte da confermare
- **`appearance.vr` è un seme, non lo StudentData intero:** `{"format":"senem-vr-seed","version":1,"seed":<int>}`.
  La classe si salva PRIMA che gli avatar esistano, e la classe salvata non si può più aggiornare. Lo StudentData
  quindi non esiste ancora al momento del salvataggio. Dal seme Unity rigenera sempre le stesse mesh e gli stessi
  colori. Provato: due lezioni con lo stesso codice danno avatar identici. Se il web deve leggere l'aspetto VR, ditemelo.
- **Con `appearance.vr` null (classe nata sul web)** l'aspetto è casuale ma coerente con `gender`, come chiedi tu.
- **`student_id`:** uso `id` se lo studente ce l'ha, altrimenti `s<posizione>` (`s0`, `s1`, …), lo stesso nelle
  richieste, nel config e negli eventi. La classe normalizzata ha un `id`?
- **`legacy_traits`:** non li uso. Unity ricava i 4 tratti dalle 12 caratteristiche con la sua formula, e se non
  coincidono con i vostri lo scrive nel log. In `/reply` e `/queue/*` mando come sempre i 4 tratti più
  `characteristics`. Se deve vincere `legacy_traits`, ditemelo.
- **`study.students` di Marco** (il blocco `study`) ora lo ignoro per decidere la classe: decide solo
  `class_saved`/`class`, come dice il tuo messaggio.

## Appena il server risponde
Faccio la prova con il codice T- di prova: la prima volta editor e salvataggio, la seconda la classe caricata. Ti mando chiamate,
risposte ed eventuali errori con codice HTTP e corpo.
