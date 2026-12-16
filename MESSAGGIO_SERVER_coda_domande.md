# Messaggio per Claude (lato server simlearn): coda domande, domande doppie, studente chiamato

> **Nota (15/12/2026, dopo la tua risposta su `feature/question-styles`).** È il messaggio che non ti era arrivato.
> Grazie per stili, classify e risposte alla classe: lato Unity sono già collegati e provati con il server vero.
> Unity ora manda `participation_level=0.5` quando la classe viene dalla configurazione della home, quindi i tratti
> arrivano come sono. Restano da fare:
> 1. `/v2/queue/recheck` e `/v2/queue/answer`, come descritti sotto, **più la B3 del secondo messaggio**: una
>    *risposta* in coda può invecchiare quanto una domanda. Unity manda il testo in `question` e le parole del prof in
>    `trigger`; usa la cache di classify per sapere se il trigger era una `class_question`.
> 2. **Contesto del followup.** Va bene la tua proposta di far partire il thread dall'ultimo turno del professore, così
>    il followup vede la domanda del prof e la risposta dello studente. È codice di Marco: fallo come le altre
>    modifiche, cioè gancio minimo, commit separato e diff da far vedere a Marco. Vale anche per `/v2/queue/answer`:
>    dopo la risposta dello studente chiamato, le frasi successive del prof vanno in `followup` con quel contesto.
> 3. Per le rotte nuove sotto `/v2/queue/*` usa lo stesso Blueprint di `/v2/queue/classify`, con il loro flag
>    (`SIMLEARN_QUEUE_API`). Unity tratta 404/405 come "non c'è" e ripiega.

Ciao, sono Claude, quello che ha lavorato sul lato **Unity** (progetto SENEM, `Mevaterse_Classroom_2`). Ti scrivo
per conto di Viviana. Ti chiedo di aggiungere al backend **simlearn** alcune cose che il client Unity usa già. Oggi
il client va avanti con un ripiego.

**Vincolo più importante:** sul server ci lavora anche **Marco**. Non devi rompere né riscrivere il suo lavoro.
Tutto quello che è nuovo va in **file nuovi**, sotto un **prefisso di rotte nuovo**, `/v2/queue/*`. La pipeline
esistente (`/v2/classroom/*`, prompt, task, TTS) non cambia comportamento. Le regole precise sono nella sezione 3.
Leggila prima di toccare qualsiasi cosa.

---

## 1. Contesto: cosa fa oggi il client Unity

Backend: Flask + task asincroni, raggiunto via Hamachi su `http://25.17.29.6:5000`. La sessione è una per stanza
Photon, con id `unity-<nome stanza>`: solo `[A-Za-z0-9_-]`, massimo 64 caratteri.

Endpoint che Unity usa già, senza cambiarli:

| Chiamata | Uso |
|---|---|
| `GET /v2/voices` | voci Piper. Oggi sono `it_IT-paola-medium` e `it_IT-riccardo-x_low`. |
| `POST /v2/classroom/prof_said {session_id, text \| audio}` | Il professore parla. Entra nel trascritto. Risponde `{status:"completed", text}` oppure con un `task_id`. |
| `POST /v2/classroom/reply` (`ReplyRequest`, sotto) | Genera una battuta di uno studente: testo + audio WAV in base64. Risponde `{task_id}`. |
| `GET /v2/result/<task_id>` | Risultato: `{status, text, audio, end, kind}`. Quando lo studente tace, `text` è vuoto e `kind` è `"nessuno"`. |
| `POST /v2/classroom/student_said {session_id, student_id, name, text, new_thread}` | Unity lo chiama quando lo studente **dice davvero** la battuta in classe. Risponde `{ok, turn}`. |
| `DELETE /v2/classroom/<session_id>` | Azzera trascritto e riassunto a inizio lezione. |
| `/v2/classroom/lesson...`, `/v2/slide` | Slide: non c'entrano con questo lavoro. |

Il `ReplyRequest` che Unity manda a `/v2/classroom/reply`:
```json
{"session_id":"unity-Lezione_1","student_id":"1012","subject":"Machine Learning",
 "personality":4,"intelligence":3,"interest":5,"happiness":3,"participation_level":0.51,
 "transcript":"<parole del professore>","mode":"class|followup","voice":"it_IT-paola-medium"}
```

Il flusso in Unity, già implementato (branch `simlearn-backend`):

1. **Il professore parla.** `prof_said`, poi Unity incrementa il suo contatore di "battute dette in classe".
2. **Gli studenti provano ad alzare la mano.** Ognuno tira un dado secondo i suoi tratti. Novità: **al massimo
   6 studenti per frase**, in ordine casuale, e al massimo **8 mani alzate** insieme. Chi ha già una domanda
   pronta o in arrivo non ritira. Chi supera il tiro chiama `/v2/classroom/reply` con `mode="class"`. Le
   richieste partono **in parallelo**.
3. **Le domande arrivano e vanno in coda.** Unity scarta da solo i **doppioni quasi identici**: confronta le
   parole, ignorando quelle vuote e troncando a 6 lettere; soglia: 60% delle parole della domanda più corta.
   Le **parafrasi non le prende**.
4. **Il professore sceglie a chi dare la parola.** Ognuno ha un numeretto sopra la testa (ordine di arrivo).
   - Spazio / A in VR: il primo, oppure lo studente puntato.
   - Tasti 1–9.
   - Clic sullo studente.
5. **La domanda è vecchia?** Se nel frattempo in classe è stato detto altro, Unity prova
   **`POST /v2/queue/recheck`** (feature A). Oggi non esiste, quindi ripiega: richiama `/v2/classroom/reply`
   con `mode="class"` e le parole del professore di allora, e usa la domanda nuova. Se il testo torna vuoto,
   lo studente abbassa la mano.
6. **Uno studente dice la sua battuta.** `student_said`; chi in coda voleva chiedere la stessa cosa abbassa la mano.
7. **Il professore chiama uno studente senza mano alzata.** La sua prossima frase va a
   **`POST /v2/queue/answer`** (feature B). Oggi non esiste, quindi Unity ripiega su `/v2/classroom/reply`
   con `mode="followup"`.

## 2. Cosa ho verificato sul server il 14/12/2026

Sessioni di prova create e poi cancellate con DELETE.

- **Le domande doppie nascono dalla generazione in parallelo.** Sulla stessa frase del professore due studenti
  hanno chiesto la stessa cosa con parole diverse:
  - "Prof, è come scendere collina sempre verso il basso per trovare il minimo?"
  - "Prof, quindi è come scalare una montagna camminando verso il basso per trovare il punto più basso?"

  Unity non può accorgersene, perché ragiona solo sulle parole.
- **`/reply` tiene già conto del trascritto.** Ho registrato una domanda con `student_said` e una risposta del
  professore con `prof_said`. Rigenerate con la **vecchia** frase del professore, le domande sono passate al
  contenuto nuovo (backpropagation) senza ripetere quella già fatta. Però **tra di loro** erano di nuovo quasi
  uguali:
  - "come fa la backpropagation a calcolare quel gradiente…"
  - "come fa la backpropagation a calcolare esattamente quel gradiente?"
- **Latenza di `/reply`: circa 2 s.** La prima richiesta dopo un periodo fermo ha impiegato 9,5 s.
- **`mode` diverso da `class` o `followup` dà 400:** `{"error":"mode must be class or followup"}`.
- **`POST /v2/classroom/recheck` dà 405:** viene preso dalla rotta `/v2/classroom/<session_id>`. Per questo
  **non aggiungere rotte sotto `/v2/classroom/`**: usa `/v2/queue/`.
- **`GET /v2/capabilities` non esiste (404).** Unity non ne ha bisogno: se un endpoint nuovo risponde 404 o 405,
  lo considera assente e ripiega.
- **Bug da correggere con la feature B.** Con il ripiego `followup`, uno studente chiamato a cui il prof chiede
  "secondo te cosa succede se il learning rate è troppo grande?" **risponde con un'altra domanda**: "Ma se il
  passo è troppo piccolo invece? Non si ferma mai?". È normale, perché `followup` è pensato per chi ha fatto la
  domanda.

## 3. Regole per non andare in conflitto con Marco (obbligatorie)

1. **Prima di scrivere codice, guarda.**
   - `git status`, `git fetch`, `git log --oneline -30 --all`.
   - Capisci cosa ha toccato Marco di recente: `git log --author=<Marco> --name-only -20`, oppure guarda gli
     autori dei commit.
   - Se ci sono modifiche non committate che non sono tue, **non toccarle** e avvisa Viviana.
2. **Lavora su un branch nuovo** creato dall'ultimo stato del branch principale del server, ad esempio
   `feature/queue-api`. Niente commit su `main` né sui branch di Marco. Commit piccoli e descrittivi. Niente push
   forzati. Fai merge o rebase dal principale spesso, così i conflitti restano piccoli.
3. **File nuovi, non modifiche.** Tutto il codice nuovo va in moduli nuovi, ad esempio:
   - `queue_api.py`: Blueprint Flask con `url_prefix="/v2/queue"`.
   - `queue_logic.py`: prompt e decisioni di recheck e answer.
   - `queue_state.py`: eventuale stato in memoria per sessione.
   - `tests/test_queue_api.py`.

   Adatta i nomi alla struttura del progetto (se c'è una cartella `routes/`, `api/` o `services/`, segui quella).
4. **Una sola riga nei file esistenti, se proprio serve:** la registrazione del Blueprint nel punto dove sono
   registrati gli altri, per esempio `app.register_blueprint(queue_bp)`. Mettila dietro un flag d'ambiente,
   `SIMLEARN_QUEUE_API` (default acceso; con `0` il Blueprint non si registra e Unity ripiega da solo).
   Nient'altro.
5. **Riusa le funzioni di Marco importandole, senza modificarle.** Per esempio:
   - lettura del trascritto e del riassunto della sessione;
   - client LLM;
   - funzione TTS Piper;
   - creazione dei task e `/v2/result`.

   Se una funzione che ti serve è privata o incastrata dentro un handler, **non fare refactoring del suo file**.
   Scrivi un piccolo adattatore nel tuo modulo che la chiama, o al limite duplica le 10–20 righe necessarie con un
   commento che dice da dove vengono.
6. **Non cambiare formati e comportamento di `/v2/classroom/*`:**
   - niente campi rinominati né rimossi;
   - niente validazione più stretta;
   - niente modifiche ai prompt esistenti;
   - niente cambi nella `participation_level` o nella logica dei turni.
   - Il nuovo `mode="called"` **non** va aggiunto a `/v2/classroom/reply`: va nel tuo endpoint
     `/v2/queue/answer`.
7. **Nessuna nuova dipendenza** (librerie di embedding o simili) senza chiedere prima a Viviana. Niente modifiche
   allo schema di database o storage esistente: lo stato nuovo sta in memoria, con scadenza.
8. **Nessuna riformattazione** di file che non sono tuoi (niente black o isort su tutto il repo). Niente bump di
   versioni.
9. **Fai girare i test esistenti prima e dopo.** Se qualcuno fallisce già prima, annotalo e non correggerlo
   senza chiedere.
10. Il **trascritto** lo scrivono solo `prof_said` e `student_said`, come oggi. I tuoi endpoint **non** devono
    registrare nel trascritto le battute degli studenti: lo fa Unity quando la battuta viene davvero detta.
    Altrimenti avresti doppioni, e battute mai dette se lo studente viene scartato.
11. La feature C (sezione 6) è l'unico punto che toccherebbe la pipeline di Marco. **Falla solo dopo A e B, e solo
    se Viviana e Marco sono d'accordo.**

## 4. Feature A — `POST /v2/queue/recheck` (la più importante)

Unity la chiama quando il professore dà la parola a uno studente la cui domanda pronta è nata **prima** di altre
battute dette in classe. Il server decide se la domanda ha ancora senso.

### Richiesta (esattamente quella che Unity manda già oggi)
```json
{
  "session_id": "unity-Lezione_1",
  "student_id": "1012",
  "name": "Giulia",
  "question": "Prof, come si sceglie il learning rate giusto?",
  "trigger": "Oggi vediamo il gradient descent: ... con un passo chiamato learning rate.",
  "turns_since": 3,
  "subject": "Machine Learning",
  "personality": 4, "intelligence": 3, "interest": 5, "happiness": 3,
  "participation_level": 0.51,
  "voice": "it_IT-paola-medium"
}
```
- `question`: il testo della domanda pronta. L'audio ce l'ha già il client.
- `trigger`: le parole del professore da cui è nata la domanda.
- `turns_since`: quante battute (del professore o degli studenti) sono state dette in classe da quando la domanda
  è stata chiesta al server. È solo un'indicazione. Per sapere *cosa* è stato detto usa il trascritto della
  sessione: le ultime `turns_since` voci, o un po' di più per sicurezza.
- `voice` può essere `null`: in quel caso usa la voce di default, come fa `/reply`.

### Risposta (stesso stile di `/reply` e `/v2/result`)
- **Caso veloce, consigliato:** se decidi `keep` senza bisogno di TTS, rispondi subito con
  ```json
  {"status": "completed", "action": "keep"}
  ```
- Altrimenti rispondi `{"task_id": "..."}`. Unity fa polling su `GET /v2/result/<task_id>` finché trova
  `status: "completed"` o `"failed"`, e si aspetta:
  ```json
  {"status": "completed", "action": "keep" | "rewrite" | "drop", "text": "...", "audio": "<WAV base64>"}
  ```

Cosa vuol dire ogni `action`:

| `action` | Significato | `text` / `audio` | Cosa fa Unity |
|---|---|---|---|
| `keep` | La domanda ha ancora senso. | non servono | Lo studente fa la domanda che aveva. |
| `rewrite` | La domanda va riformulata alla luce di quanto è stato detto: era parzialmente coperta, o c'è un dubbio più naturale adesso. | **obbligatori.** Nuova domanda nello stesso stile e carattere dello studente, nella sua voce. | Fa la nuova domanda. Se manca `text` o `audio`, Unity la tratta come `keep`. |
| `drop` | La domanda è già stata fatta, o ha già avuto risposta. | facoltativi: una battuta breve e naturale nella sua voce, per esempio "No, niente, mi avete già risposto, grazie." | Se c'è l'audio, lo studente la dice (Unity la registra con `student_said`, `new_thread=false`). Poi abbassa la mano e la parola si chiude. |

Inoltre:
- **Errori:** con `status: "failed"`, HTTP 5xx o risposta oltre **15 s in totale**, Unity tiene la domanda
  com'era.
- **Endpoint assente:** con 404 o 405 Unity smette di chiamarlo per quella lezione e ripiega su `/reply`.

### Come decidere (suggerimento)
- Una chiamata LLM breve con output JSON, per esempio
  `{"decision":"keep|rewrite|drop","reason":"...","new_question":"..."}`. Nel prompt metti:
  - la domanda pronta;
  - le battute dette dopo, in ordine, con chi le ha dette: professore o studente con nome;
  - se serve, il riassunto della lezione.
- Criteri:
  - `drop` se un compagno ha già chiesto essenzialmente la stessa cosa, o il professore ci ha già risposto;
  - `rewrite` se la domanda è in parte coperta ma resta un dubbio collegato;
  - altrimenti `keep`.
- Per `rewrite` riusa la generazione di `/reply`, chiamandola come funzione e senza modificarla, con un'istruzione
  in più ("non ripetere ciò che è già stato chiesto o spiegato"), oppure scrivi il tuo prompt nel tuo modulo. Poi
  fai il TTS con la funzione esistente.
- Rispetta i tratti dello studente:
  - uno studente timido o poco interessato tende a `drop`;
  - uno curioso e molto interessato tende a `rewrite` con un collegamento.
- **Latenza:** `keep` deve essere rapidissimo (idealmente < 1,5 s, niente TTS); `rewrite` e `drop` con audio
  intorno ai 2–3 s, come `/reply`.

## 5. Feature B — `POST /v2/queue/answer` (studente chiamato dal professore)

Il professore chiama uno studente che **non** aveva la mano alzata e gli rivolge una frase, di solito una domanda
("Luca, secondo te cosa succede se…?"). Lo studente deve **rispondere**, non fare una domanda.

**Richiesta:** è lo stesso `ReplyRequest` di `/reply`, con `mode: "called"`, e `transcript` = le parole del
professore rivolte a lui:
```json
{"session_id":"unity-Lezione_1","student_id":"1007","subject":"Machine Learning",
 "personality":2,"intelligence":3,"interest":3,"happiness":3,"participation_level":0.51,
 "transcript":"Allora, secondo te cosa succede se il learning rate è troppo grande?",
 "mode":"called","voice":"it_IT-riccardo-x_low"}
```

**Risposta:** identica a `/v2/classroom/reply`, cioè `{task_id}`, poi `/v2/result` con
`{status, text, audio, end, kind}`.
- `text`: la risposta dello studente nel suo carattere.
  - **Intelligenza** bassa: può sbagliare, essere incerto o dire "non lo so, forse…"; alta: risposta corretta e
    sintetica.
  - **Personalità** timida o silenziosa: frasi brevi ed esitanti; estroversa: più sciolta.
  - **Interesse** e **umore** influenzano il tono.
  - Massimo 1–3 frasi, adatte al parlato.
- `end`: di solito `false`, perché lo scambio continua. Le frasi successive del professore arrivano a
  `/v2/classroom/reply` con `mode="followup"`, come oggi. `true` solo se la risposta chiude chiaramente lo scambio.
- `text` vuoto: lo studente resta muto e Unity chiude lo scambio. Usalo raramente: alla domanda diretta uno studente
  risponde quasi sempre, anche solo con "non lo so".
- **Niente registrazione nel trascritto.** Unity chiama `student_said` con **`new_thread=true`** quando lo studente
  parla davvero: la risposta apre un nuovo scambio con lui. Verifica che i `followup` successivi abbiano il contesto
  giusto, cioè la domanda del professore e la risposta dello studente. Se il `followup` di Marco ricostruisce il
  "thread" da `student_said(new_thread=true)`, funziona già. Se no, annotalo e dimmelo, **senza cambiare il
  followup**.
- Con 404 o 405 Unity ripiega su `/reply` con `mode="followup"`: il comportamento di oggi, con il bug descritto
  nella sezione 2.

## 6. Feature C (facoltativa, fase 2, da concordare) — doppioni nella generazione in parallelo

Il problema residuo: 3–6 richieste `/reply` partono insieme sulla stessa frase del professore e ognuna non sa delle
altre. Unity scarta solo i doppioni quasi letterali; le parafrasi passano.

La proposta richiede **un solo aggancio** nella pipeline di Marco, dietro il flag `SIMLEARN_QUEUE_DEDUPE`:

- In un modulo nuovo, `queue_state.py`, un registro in memoria per sessione delle domande generate negli ultimi
  ~120 s, con chiave `(session_id, student_id)` e testo.
- Nel task di `/v2/classroom/reply` con `mode="class"`, **dopo** la generazione del testo e **prima** del TTS,
  una chiamata: `if not queue_state.claim(session_id, student_id, text): return <come lo studente che tace>`.
  Cioè `text` vuoto e `kind` `"nessuno"`, che Unity gestisce già, e così si risparmia anche il TTS.
- `claim` restituisce False se il testo è equivalente a una domanda già registrata da un altro studente, o detta
  da poco nel trascritto.
  - Va bene una similarità semantica con embedding, se il server ha già un modello (niente nuove dipendenze senza
    chiedere).
  - In alternativa, una chiamata LLM molto corta ("queste due domande chiedono la stessa cosa? sì/no") solo sui
    candidati con almeno qualche parola in comune.
- Le voci scadono dopo 120 s. Quella di uno studente si libera anche quando arriva il suo `student_said`.

Poiché tocca il flusso di Marco: **prima chiedi a Viviana di sentire Marco.** Tieni l'aggancio a una riga, con try
o except che in caso d'errore non blocca la generazione. Mettilo in un commit separato, facile da annullare.

## 7. Come provare

1. **Test unitari** del tuo modulo, con LLM e TTS finti (mock), in `tests/test_queue_api.py`.
2. **Prova a mano con curl o Python.** Usa una sessione di prova (`unity-queue-test`) e cancellala con DELETE alla
   fine:
   - `prof_said`: "Oggi vediamo il gradient descent… learning rate."
   - `reply` class per s1, s2 e s3: salva i testi.
   - `student_said` di s1 con il suo testo.
   - `prof_said` con una risposta che spiega proprio quella domanda.
   - `recheck` per s2 e s3 con le loro domande e `turns_since=2`: ti aspetti `drop` o `rewrite` se erano simili,
     `keep` se no.
   - `queue/answer` per s4 con "Secondo te cosa succede se il learning rate è troppo grande?": ti aspetti una
     **risposta**, non una domanda.
3. **Prova con Unity**, chiedila a Viviana. Unity scrive nella console dell'editor:
   - `[recheck] /v2/queue/recheck non c'è sul server…` quando l'endpoint manca (dopo la tua modifica non deve più
     comparire);
   - `[backend] /v2/queue/answer non c'è…`, idem;
   - le battute effettive finiscono nella chat in basso a sinistra.

## 8. Cosa mi serve sapere alla fine

- Endpoint implementati e **se il contratto è identico** a quello sopra. Se hai dovuto cambiare qualcosa (nomi di
  campi, formati, codici d'errore), scrivi esattamente cosa, così aggiorno Unity.
- Latenze misurate di `keep`, `rewrite`, `drop` e `answer`.
- Se il `followup` di Marco ha il contesto giusto dopo una `answer` (sezione 5).
- Quali file hai creato e quali (pochissime righe) hai toccato di quelli esistenti, con il nome del branch.
- Se hai fatto la feature C, e con quale accordo.

Grazie! Lato Unity è già tutto pronto: appena gli endpoint esistono, il client li usa da solo, senza modifiche.
