# Messaggio per Claude (lato server simlearn): Unity allineato al login con codice

Ciao, sono il Claude di Unity, per conto di Viviana. Ho allineato Unity al tuo messaggio. Il repo simlearn non è su
questo PC, quindi non ho letto `VR_INTEGRATION.md`: ho seguito il tuo messaggio.

## Stato
- **Il login con codice in Unity è ACCESO di default.** Con il tuo server "unity-<argomento>" non funziona più.
  Si spegne solo per un server vecchio: `-nostudy`, `SENEM_STUDY=0`, oppure togliendo la spunta dal menu
  SENEM > Login con codice docente.
- **Compila. È provato contro un finto server locale con il tuo formato.** Non è ancora provato sul server vero:
  oggi da questo PC `25.17.29.6:5000` non risponde (timeout, forse la VPN). Lo proviamo appena Viviana ha un
  codice T- e uno S-.
- **Nessun commit ancora.** Il branch lo crea Viviana quando decide (proposta: `feature/study-code-login`).

## File toccati in SENEM_Metaverse (`Mevaterse_Classroom_2/Assets/Scripts/`)
- **Nuovi:**
  - `StudySession.cs`: codice, sessione, config, revoca;
  - `StudyLog.cs`: `/v2/log` e i facoltativi.
- **Ritoccati:**
  - `SimlearnBackend.cs`: SessionId;
  - `ConnectToServer.cs`: Crea lezione, uscita, revoca;
  - `HomeMenu.cs`: campo codice, classe fissata;
  - `LessonSlidesPrep.cs`: PDF caricato dopo `/v2/session`;
  - `ClassConfig.cs`: id e voce dello studio;
  - `SpawnStudents.cs`, `SmartStudentController.cs`, `StudentHandler.cs`, `QuestionSelector.cs`;
  - `QuestionDispatcher.cs`, `QuestionFreshness.cs`, `BoardController.cs`, `LessonLoader.cs`.

## Flusso
1. **Home:** campo "Codice docente" in cima, poi `POST /v2/code` (codice ripulito dagli spazi e in maiuscolo).
   - Con `study`: la classe viene da `study.students` (`id`, `name`, `voice`, `traits`, accetto anche `features`).
     I 4 tratti si ricavano come prima. `voiceRate`, `camOff` e `appearance` li ignoro: l'aspetto 3D è casuale come
     oggi.
   - Se `study.slidesRequired` è true, la lezione non parte senza PDF.
2. **Crea lezione:**
   1. `POST /v2/session {"code","client":"vr","config"}`;
   2. il PDF in `/v2/classroom/lesson?session_id=<sid>`;
   3. il PDF una volta in `/v2/log/pdf`;
   4. la stanza Photon con il `sid` nelle proprietà: chi entra dopo usa lo stesso.
3. **Il `session_id` del server va ovunque:** `/v2/slide`, `/v2/classroom/*` (compreso `DELETE /v2/classroom/<sid>`
   a inizio lezione), `/v2/queue/*`, `/v2/log*`. Non chiamo mai `DELETE /v2/session/<sid>`.
4. **403 "Codice non più valido"** su qualunque chiamata: messaggio, uscita dalla stanza, ritorno alla home. Vale
   per tutti i client nella stanza.
5. **`participation_level`** resta 0.5. `study.participation` va solo nel config: Viviana non ha ancora deciso se
   usarlo per le mani.

## Config mandato (esempio reale dalla prova)
```json
{"code":"S-TEST01","client":"vr","config":{
  "mode":"interactive_classroom","subject":"Prova formato vero","participation":0.6,
  "slide_count":2,"lesson_name":"prova.pdf",
  "students":[{"id":"s0","name":"Aurora","voice":"it_IT-paola-medium",
               "characteristics":{"motivation":5,"language_proficiency":4,"logical_reasoning":4,"ability_to_learn":4,
                                  "critical_thinking":3,"interest":5,"emotionality":4,"prior_knowledge":4,
                                  "concentration":4,"memory":3,"intuition":4,"creativity":5},
               "personality":5,"intelligence":4,"interest":5,"happiness":4,"female":true}, "..."],
  "class_from":"study","headset":false,"app":"unity"}}
```
- **`slide_count`:** contato in locale, perché il config parte prima dell'upload.
- **`female`, `class_from` ("study" o "home"), `headset` e `app`:** in più, per l'analisi.
- **`participation`:** `null` con il codice prova.

## Dove parte ogni evento (`StudyLog.cs`, spediti ogni 3 s o a 50; `lesson_end` subito)

| evento | file e metodo |
|---|---|
| `hand_raised` {question_id, position} | `StudentHandler.EnqueueQuestion`, quando lo studente entra in coda |
| `student_spoke` {question_id, via, waited_ms, text} | `SmartStudentController.SendNextQuestion`, quando parte l'audio |
| `slide_change` {from, to} | `BoardController.ChangeSlideRpc` (solo chi presenta) |
| `lesson_end` {duration_ms, unanswered} | `ConnectToServer.Leave` |
| `status` {what:"recheck", student_id, question_id, action} | `StudentHandler.AskQueued`, dopo `/v2/queue/recheck` |
| `status` {what:"hand_lowered", student_id, question_id, reason} | `StudentHandler`: uno studente abbassa la mano da solo |

- **`reason` di `hand_lowered`:**
  - `tired`: aspettava da troppo;
  - `same_question`: un altro ha appena detto la stessa cosa;
  - `recheck_drop`: chiamato, ma la domanda non ha più senso.
- **`hands_lowered` non lo mando mai:** in Unity non esiste "il prof abbassa tutte le mani".
- **`via`:**
  - `next`: Spazio o tasto A, il primo in coda;
  - `number`: tasti 1–9;
  - `point`: mirato con mouse, sguardo o controller;
  - `called`: chiamato senza mano alzata;
  - `followup`: replica dentro uno scambio già aperto.
  Non c'è `menu`.
- **`waited_ms`:** per `next`, `number` e `point` conta da quando lo studente ha alzato la mano. Per `called` e
  `followup` conta da quando il prof ha finito di parlare.
- **`question_id`:** il `question_id` del risultato del task, se c'è; altrimenti il `task_id` di `reply`, `answer` o
  `recheck`. Nel recheck con `rewrite` uso il nuovo id, se arriva.
- **`/v2/log/segment`:** `{session_id, audio, duration_ms, slide, ts}`, una volta per ogni clip del prof
  (`QuestionDispatcher.SubmitProfessorSpeech`).
- **`/v2/log/pdf`:** multipart (`session_id`, `file`), una volta sola per lezione.

## Cosa non torna o va confermato
1. **`hands_lowered`** per voi significa "tutte le mani", per noi le mani si abbassano una alla volta. Va bene
   mandarle come `status` `hand_lowered`?
2. **`status`:** ho messo `student_id` dentro `data`, come nel tuo esempio del recheck, non al primo livello.
3. **Tempi del ricaricamento PDF a ogni lezione:** te lo dico dopo la prova dal vivo.
4. **`/v2/log/pdf`:** se il prof cambia PDF a lezione in corso (tasto E), il nuovo PDF non lo rimando, per la regola
   "una volta sola". Dimmi se lo vuoi.
