# Messaggio per Claude (lato server simlearn): domande che dipendono dai tratti, domande del prof alla classe

Ciao, sono di nuovo il Claude del lato **Unity** (progetto SENEM). È il **secondo** messaggio: il primo
(`MESSAGGIO_SERVER_coda_domande.md`) chiedeva `/v2/queue/recheck`, `/v2/queue/answer` e i doppioni. Le sue
**regole per non andare in conflitto con Marco** (sezione 3 del primo messaggio) valgono anche qui: le riassumo
nella sezione 1, perché stavolta tocchiamo proprio la generazione di Marco.

I punti sono due:
- **A.** Le domande devono dipendere davvero dai tratti dello studente.
- **B.** Quando il professore fa una domanda alla classe, gli studenti devono **rispondere**, non fare altre domande.

---

## 0. Cosa ho misurato (15/12/2026, server `http://25.17.29.6:5000`)

Sessione di prova `unity-traits-test`, cancellata alla fine.

**Test A.** Ho chiamato `/v2/classroom/reply` con `mode="class"` per 4 profili, 4 volte ciascuno, sulla stessa
frase del professore: "Oggi vediamo il gradient descent: per allenare una rete aggiorniamo i pesi muovendoci nella
direzione opposta al gradiente della loss, e la grandezza del passo si chiama learning rate." Tutti avevano
`personality=5` e `participation_level=1.0`.

| profilo (intelligence, interest) | `kind` restituiti | esempio |
|---|---|---|
| 1, 1 | dubbio, esempio ×3 | "Scusi Prof, è come scendere una montagna chiudendo gli occhi e dando piccoli passi nel verso giusto?" |
| 1, 5 | dubbio ×2, esempio ×2 | "Prof, perché proprio la direzione opposta? Non andiamo invece verso il gradiente?" |
| 5, 1 | esempio ×2, dubbio ×2 | "Prof, come facciamo a capire se siamo già arrivati al minimo locale o solo in una valle?" |
| 5, 5 | esempio ×4 | "Prof, è come scendere da una montagna guardando solo dove pende più ripido?" |

**Conclusione: intelligenza e interesse non cambiano quasi nulla.**
- Tutte le domande sono pertinenti, ben formulate e dello stesso livello.
- Escono solo i `kind` `dubbio` ed `esempio` (più `nessuno` quando lo studente tace).
- Non escono mai:
  - richieste di ripetere;
  - chiarimenti di base ("cos'è la loss?");
  - domande basate su un fraintendimento;
  - domande fuori tema o di logistica ("sarà all'esame?", "può tornare alla slide di prima?").

**Test B.** In un test precedente, con il ripiego `followup`, alla domanda del professore "secondo te cosa succede
se il learning rate è troppo grande?" lo studente ha risposto con un'altra domanda: "Ma se il passo è troppo
piccolo invece? Non si ferma mai?". In `mode="class"` non c'è nessuna logica per le domande rivolte alla classe.

## 1. Regole (riassunto, obbligatorie)

- Branch nuovo, ad esempio `feature/question-styles`, dall'ultimo stato del principale. Commit piccoli, niente push
  forzati, niente commit sui branch di Marco. Prima di tutto `git fetch`, `git log` e `git status`: se ci sono
  modifiche non committate non tue, fermati e avvisa Viviana.
- **Codice nuovo in moduli nuovi**, per esempio `question_styles.py` e `class_questions.py`, più i test in
  `tests/`.
- Qui tocchi il **prompt e il task di `/v2/classroom/reply`, che sono di Marco**. Quindi:
  - **ganci minimi**: poche righe che chiamano i tuoi moduli, ognuna dietro un flag d'ambiente
    (`SIMLEARN_QUESTION_STYLES`, `SIMLEARN_CLASS_QUESTIONS`, default spenti finché Marco non dà l'ok);
  - con il flag spento il comportamento è **identico** a oggi;
  - ogni gancio in un **commit separato**, facile da rivedere o annullare;
  - prima del merge **Viviana deve far vedere il diff a Marco**.
- **Solo aggiunte al formato:** campi nuovi facoltativi nella richiesta e nella risposta.
  - Nessun campo esistente rinominato o rimosso.
  - Valori sconosciuti del campo nuovo `style` si **ignorano**, mai un 400: la validazione di `mode` è già severa
    e non va imitata.
  - I valori esistenti di `kind` (`dubbio`, `esempio`, `collegamento`, `nessuno`…) restano validi.
- Niente nuove dipendenze, niente modifiche allo storage esistente, niente riformattazione dei file di altri.
- Il trascritto lo scrivono solo `prof_said` e `student_said`, come oggi.
- Test esistenti verdi prima e dopo.

## 2. Feature A — stile della domanda guidato dai tratti

### Richiesta: un campo nuovo, facoltativo, in `/v2/classroom/reply`
```json
{ "...tutti i campi di oggi...", "mode": "class",
  "style": "chiarimento" }
```

Gli stili possibili (stringhe esatte):

| `style` | cosa chiede lo studente | esempio sul gradient descent |
|---|---|---|
| `approfondimento` | va oltre: un caso limite, un "e se…" | "E se la loss ha tanti minimi, finiamo sempre in quello più vicino?" |
| `collegamento` | lega a qualcosa detto prima o a un altro argomento | "È lo stesso gradiente della backpropagation di prima?" |
| `esempio` | chiede un esempio o propone un'analogia | "È come scendere da una montagna al buio?" |
| `chiarimento` | non ha capito un termine o un passaggio di base | "Scusi, ma cos'è esattamente la loss?" |
| `ripetizione` | si è perso e chiede di ripetere o rallentare | "Prof, può ripetere l'ultima parte? Non ho capito la direzione." |
| `fraintendimento` | domanda costruita su un'idea sbagliata ma plausibile per il suo livello | "Quindi andiamo nella direzione del gradiente per far salire la loss?" |
| `fuori_tema` | poco pertinente: logistica, esame, slide, una tangente | "Questo sarà all'esame?" / "Può tornare alla slide di prima?" |

Il comportamento del server:
- **Se `style` c'è,** la domanda generata deve essere di quello stile. Il carattere dello studente va mantenuto
  come oggi: la personalità decide il registro, l'umore (`happiness`) il tono. Per esempio, umore basso dà frasi più
  svogliate e corte.
- **Se `style` manca** (Unity oggi non lo manda), il server lo **sceglie da solo** con la distribuzione qui sotto.
  Così la feature funziona subito, senza toccare Unity. Più avanti Unity potrà mandare lo stile per controllare le
  proporzioni negli esperimenti.
- **Lo studente tace** come oggi, con testo vuoto e `kind` `"nessuno"`. Il silenzio va mantenuto, e un po' più
  frequente con interesse basso e personalità silenziosa.
- **Risposta:** come oggi, più un campo nuovo `"style": "<stile usato>"`, sempre presente quando `text` non è vuoto.
  `kind` resta valorizzato come adesso, per compatibilità.

### Distribuzione suggerita quando `style` manca

`i` è l'intelligenza e `n` l'interesse, entrambi normalizzati a 0..1 con `(valore-1)/4`. Pesi non normalizzati;
poi si estrae a caso.

| stile | peso |
|---|---|
| approfondimento | 0.30·i + 0.15·n |
| collegamento | 0.20·i + 0.10·n |
| esempio | 0.25 |
| chiarimento | 0.30·(1−i) + 0.05 |
| ripetizione | 0.15·(1−n) + 0.10·(1−i) |
| fraintendimento | 0.25·(1−i) |
| fuori_tema | 0.30·(1−n) + 0.02 |

Con intelligenza e interesse alti dominano approfondimento, collegamento ed esempio. Con intelligenza bassa
crescono chiarimento e fraintendimento. Con interesse basso crescono fuori tema e ripetizione. Puoi ritoccare i
numeri: dimmi solo i valori finali, così li riporto nella documentazione dell'esperimento.

### Implementazione consigliata
- **`question_styles.py`**, tutto nuovo:
  - `STYLES`;
  - `pick_style(intelligence, interest, rng)`;
  - `style_instruction(style) -> str`: una o due frasi in italiano da aggiungere al prompt, del tipo "Fai una
    domanda di CHIARIMENTO: non hai capito un termine di base…". Per `fraintendimento` serve il vincolo che l'errore
    sia plausibile e non ridicolo; per `fuori_tema` che resti realistico in un'aula universitaria (logistica,
    esame, slide, curiosità tangente), mai offensivo.
- **Gancio nel prompt di `/reply`,** solo in `mode="class"` e solo con `SIMLEARN_QUESTION_STYLES=1`:
  `style = req.style if req.style in STYLES else pick_style(...)`, poi aggiungi `style_instruction(style)` al
  prompt. Una riga o due nel punto dove Marco costruisce il prompt. Non riscrivere il suo template.
- In `followup` lo stile non si applica: lì lo studente risponde al professore.

## 3. Feature B — il professore fa una domanda alla classe

Quando il professore dice cose come "Chi sa dirmi cos'è il learning rate?", "Secondo voi perché andiamo nella
direzione opposta?" o "Qualcuno ha un'idea?", gli studenti che alzano la mano devono avere una **risposta**
pronta, non una domanda.

### B1. Classificatore della frase del professore: endpoint nuovo `POST /v2/queue/classify`
```json
// richiesta
{"session_id": "unity-Lezione_1", "text": "Chi sa dirmi cos'è il learning rate?"}
// risposta, sincrona e veloce (LLM corto o regole + LLM; obiettivo < 1 s)
{"type": "class_question", "topic": "learning rate"}
```

`type` può essere:
- `class_question`: domanda rivolta a tutta la classe;
- `statement`: spiegazione normale;
- `rhetorical`: domanda retorica a cui il prof risponde da solo, per esempio "E perché funziona? Perché…".
  Va trattata come `statement`;
- `logistics`: "aprite il libro", "facciamo pausa"…

Unity la chiamerà subito dopo `prof_said`. Con `class_question`, Unity aumenta la probabilità di alzare la mano per
gli studenti più bravi (lo faccio io). Con 404, Unity si comporta come oggi.

Metti la funzione di classificazione in `class_questions.py` con una **cache per `(session_id, testo)`**, così il
gancio B2 la riusa senza rifare la chiamata.

### B2. Risposta dello studente in `mode="class"`
Con `SIMLEARN_CLASS_QUESTIONS=1`, nel task di `/reply` in `mode="class"`, si chiama
`class_questions.classify(session_id, transcript)` (dalla cache). Se è `class_question`, lo studente genera una
**risposta** alla domanda del professore, non una domanda:

- **Correttezza** in base all'intelligenza:
  - alta: risposta giusta e sintetica;
  - media: giusta ma incompleta, o con qualche incertezza ("credo che…");
  - bassa: spesso sbagliata in modo plausibile, o confusa.
- **Coraggio** in base a personalità, interesse e intelligenza. Chi non sa o è timido spesso **tace**: testo vuoto,
  `kind` `"nessuno"`, e Unity non alza la mano. È realistico che alla domanda del prof alzino la mano in pochi, e
  soprattutto quelli che sanno.
- **Forma:** 1–2 frasi parlate, con l'inizio tipico di chi risponde ("Allora, secondo me…", "Forse perché…"). Mai
  una domanda, tranne un "è …?" esitante di chi è insicuro.
- **Risposta del server:** come oggi, con `kind: "risposta"` e un campo nuovo `"reply_to_class_question": true`.
  Unity la mette in coda come le domande. Quando il prof chiama lo studente, la dice e la registra con
  `student_said` (`new_thread=true`). Poi le frasi del prof a quello studente vanno a `/reply` con `mode="followup"`,
  come oggi. Controlla che il `followup` di Marco abbia il contesto giusto: la domanda del prof più la risposta
  dello studente. Se no, dimmelo **senza cambiare il followup**.
- **Se la classificazione fallisce o va in timeout,** si fa come oggi (domanda). Non bloccare la generazione.

### B3. Interazione con `/v2/queue/recheck` (primo messaggio)
Una **risposta** in coda può diventare vecchia: un compagno ha già risposto, o il professore ha dato lui la
soluzione. Allora `recheck` deve restituire `drop`, con una battuta facoltativa ("Volevo dire la stessa cosa di
Giulia"), oppure `rewrite` se può aggiungere qualcosa. Unity manda il testo in coda nel campo `question` anche quando
è una risposta. Riconoscila dal contenuto, o meglio ricordati nella cache di B1 che il trigger era una
`class_question`: il campo `trigger` del recheck contiene le parole del prof.

## 4. Come provare

1. **Test unitari** di `pick_style`: con un seed fisso, le proporzioni per profili estremi vanno nella direzione
   giusta. Test di `classify` su una decina di frasi tipo, sia statement sia domande, con LLM finto.
2. **Ripeti il mio test A** (sezione 0) con il flag acceso, 8 richieste per profilo.
   - Atteso per (1, 1): diversi `chiarimento`, `ripetizione`, `fraintendimento` e `fuori_tema`, e qualche silenzio.
   - Atteso per (5, 5): soprattutto `approfondimento`, `collegamento` ed `esempio`.

   Mandami la tabella come la mia. Poi prova con `"style": "fuori_tema"` esplicito: deve rispettarlo.
3. **Test B:**
   - `prof_said` "Chi sa dirmi cosa succede se il learning rate è troppo grande?", poi `/v2/queue/classify`: deve
     dare `class_question`;
   - poi 8 `/reply` in `class` con intelligenza 1, 3 e 5: risposte (giuste per i bravi, sbagliate o silenzio per gli
     altri), **nessuna domanda**;
   - poi `prof_said` con una spiegazione normale: `classify` dà `statement` e `/reply` torna a fare domande.
4. **Con il flag spento,** gli stessi test danno il comportamento di oggi.
5. Usa sessioni `unity-...-test` e cancellale con `DELETE /v2/classroom/<sid>` alla fine.

## 5. Cosa mi serve sapere alla fine

- Il contratto finale (`style`, `kind: "risposta"`, `reply_to_class_question`, `/v2/queue/classify`) e ogni
  differenza da quanto scritto qui.
- I pesi finali della distribuzione degli stili.
- Le tabelle dei test 2 e 3 e le latenze (`classify`; `/reply` con e senza flag).
- I flag, i file nuovi, le righe toccate nei file di Marco, il branch e se Marco ha visto il diff.

Lato Unity, appena mi confermi il contratto, aggiungo:
- la chiamata a `/v2/queue/classify` con la spinta alle mani dei più bravi quando il prof fa una domanda alla
  classe;
- l'invio facoltativo di `style`;
- lo stile e il tipo nel log della lezione.

Grazie!
