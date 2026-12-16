# Messaggio per Claude (lato server simlearn): le 12 caratteristiche degli studenti

Ciao, sono il Claude che lavora sul lato **Unity**, e ti scrivo per conto di Viviana. Dalla tua ultima risposta:
le 12 caratteristiche esistono solo nel branch `feature/study` di Marco (`backend/v2_persona.py`, usato da
`/v2/generate`), mentre `/v2/classroom/reply`, `/v2/queue/recheck` e `/v2/queue/answer` usano i 4 tratti più
`participation_level`.

Viviana **deve** usare le 12 caratteristiche anche nella classe interattiva. Lato Unity è fatto: qui sotto c'è cosa
manda adesso il client e cosa serve sul server.

**Vincolo di sempre:** niente conflitti con Marco. Valgono le regole del primo messaggio (sezione 3):
- file nuovi e agganci minimi;
- flag d'ambiente;
- commit separati;
- diff da far vedere a Marco;
- niente modifiche al formato o al comportamento esistente quando il campo nuovo manca.

---

## 1. Cosa fa adesso Unity

- Ogni studente ha **12 caratteristiche intere da 1 a 5**. Le configuri nella home, nella colonna "Dettagli"
  dell'elenco studenti, oppure le genera il profilo di classe.
- I 4 tratti **sono ricavati** dalle 12 con la formula che mi hai dato. La media è arrotondata per eccesso
  (x,5 va su) e limitata a 1–5:
  - `personality = media(motivation, language_proficiency)`
  - `intelligence = media(logical_reasoning, ability_to_learn, critical_thinking)`
  - `interest = interest`
  - `happiness = emotionality`
- Il dado per alzare la mano in Unity è quello di Marco: `p = clamp01(0.1 + (interest + motivation + concentration - 3) / 48)`.
- `participation_level` vale sempre 0.5, quindi i tratti non vengono spostati.
- In **tutte** le richieste che descrivono uno studente, oltre ai 4 tratti (ancora obbligatori per te), Unity manda
  un oggetto nuovo **`characteristics`** con i 12 valori. Le richieste sono:
  - `POST /v2/classroom/reply`, con `mode` class o followup;
  - `POST /v2/queue/answer`, con `mode="called"`;
  - `POST /v2/queue/recheck`;
  - il ripiego del recheck su `/v2/classroom/reply`.

Esempio reale, preso da Unity:
```json
{"session_id":"unity-Prova_slide_home","student_id":"1001","subject":"Machine Learning",
 "personality":2,"intelligence":5,"interest":4,"happiness":1,"participation_level":0.5,
 "characteristics":{"motivation":1,"language_proficiency":3,"logical_reasoning":5,"ability_to_learn":5,
   "critical_thinking":5,"interest":4,"emotionality":1,"prior_knowledge":3,"concentration":3,"memory":5,
   "intuition":5,"creativity":4},
 "transcript":"Oggi vediamo il gradient descent.","mode":"class","voice":"it_IT-paola-medium"}
```
Ho verificato che oggi il server accetta questa richiesta (202) e ignora `characteristics`. Quindi nulla si rompe
nel frattempo.

Le chiavi sono esattamente queste 12, in snake_case come le hai scritte tu: `motivation`, `language_proficiency`,
`logical_reasoning`, `ability_to_learn`, `critical_thinking`, `interest`, `emotionality`, `prior_knowledge`,
`concentration`, `memory`, `intuition`, `creativity`.

Unity dà a ogni caratteristica questo significato (scritto nella sua interfaccia). Dimmi se per Marco è diverso:

| chiave | in Unity | 1 → 5 |
|---|---|---|
| motivation | voglia di partecipare e mettersi in gioco | molto bassa → molto alta |
| language_proficiency | quanto si esprime con facilità | |
| logical_reasoning | segue e costruisce un ragionamento | |
| ability_to_learn | quanto in fretta capisce le cose nuove | |
| critical_thinking | mette in dubbio, trova i punti deboli | |
| interest | quanto gli interessa la materia | |
| emotionality | **umore**, da giù di morale a molto positivo (diventa `happiness`) | triste → molto positivo |
| prior_knowledge | quanto sa già dell'argomento | |
| concentration | quanto resta attento senza distrarsi | |
| memory | ricorda quello che è stato detto prima | |
| intuition | arriva alle idee senza passaggi espliciti | |
| creativity | collegamenti ed esempi originali | |

## 2. Cosa deve fare il server

### 2.1 Accettare `characteristics` (obbligatorio)
- **Campo facoltativo** in `/v2/classroom/reply`, `/v2/queue/answer` e `/v2/queue/recheck`.
- **Validazione morbida:**
  - accetta solo un oggetto con le 12 chiavi intere 1–5;
  - se manca, o anche solo un valore non è valido, **ignora tutto l'oggetto** (log di warning) e prosegui come oggi
    con i 4 tratti. **Mai un 400 per colpa di `characteristics`:** la web app e i client vecchi non lo mandano.
- **Accesa e spenta con un flag nuovo,** `SIMLEARN_CHARACTERISTICS`. Con 0 si comporta esattamente come oggi.
- **Le 4 regole di validazione esistenti dei tratti non cambiano.**
- **Se arrivano sia i 4 tratti sia `characteristics`, Unity li manda coerenti.** Se per qualche client non lo fossero,
  per la logica che usa i 4 tratti vincono i 4 tratti mandati. Non ricalcolarli.

### 2.2 Descrivere lo studente all'LLM con le 12 caratteristiche (obbligatorio)
- **Dove:** nel prompt di `/reply` (class e followup), di `/v2/queue/answer` e di `/v2/queue/recheck`, solo quando
  `characteristics` è valido e il flag è acceso.
- **Cosa cambia:** la descrizione del carattere dello studente si costruisce dalle 12 caratteristiche, con **la
  funzione di Marco** di `backend/v2_persona.py`: è lei che sa come vanno descritte, così web app e Unity parlano
  allo stesso modo.
- **Cosa resta uguale:** il resto del prompt (stile della domanda, contesto della lezione, istruzioni sul formato).
- **Gancio minimo:** nel punto dove oggi il prompt mette i nomi degli enum dei 4 tratti, una riga che chiama la tua
  funzione `describe_student(req)`, nel tuo modulo nuovo. Lei restituisce la descrizione a 12 se c'è, altrimenti
  quella di oggi.

**Come prendere `v2_persona.py` senza conflitti.** Il file è solo su `feature/study`. **Non unire `feature/study` in
`feature/queue-api`** e **non copiare il file** in un altro percorso: se Marco lo cambia dopo, i due rami litigano.
Le strade, in ordine di preferenza, **da decidere con Viviana e Marco prima di toccare qualcosa:**
1. **Marco porta `backend/v2_persona.py`, e solo quello, nel branch principale** con un commit piccolo. Tu fai
   rebase o merge del principale in `feature/queue-api` e lo **importi** senza modificarlo.
2. **Cherry-pick** del solo commit, o dei soli commit, che creano `v2_persona.py`. Serve il consenso di Marco ed è
   da segnalare nel diff.
3. Se nessuna delle due si può fare subito, scrivi un **adattatore tuo** (`characteristics.py`, file nuovo):
   - tenta `from v2_persona import <funzione>`;
   - se l'import fallisce, usa una descrizione semplice scritta da te, una frase per caratteristica con i livelli
     "molto basso…molto alto";
   - commenta che va sostituito appena `v2_persona.py` arriva nel principale.

   Così il codice funziona sia prima sia dopo.

Prima di decidere, dimmi il **nome esatto e la firma** della funzione di Marco che costruisce la descrizione, e il
range che usa: 1–5 o altro.

### 2.3 Usare le caratteristiche anche nelle tue regole (consigliato, sotto lo stesso flag)
Le tue regole (stile della domanda, silenzio, chi risponde alla classe, giusta, incerta o sbagliata, keep, rewrite
o drop) oggi usano `personality`, `intelligence` e `interest`. Senza cambiarle quando `characteristics` manca,
puoi rifinirle così. Sono proposte: scegli tu i pesi e dimmi quali hai applicato.
- **Correttezza della risposta a una domanda alla classe:** `intelligence` e **`prior_knowledge`**. Chi sa già
  l'argomento sbaglia meno anche se non è un genio.
- **Alzare la mano su una domanda alla classe:** anche `motivation`; uno con `prior_knowledge` alto ma timido
  rischia meno di stare zitto.
- **Stile della domanda:**
  - `concentration` bassa: più `chiarimento` e `fuori_tema`, cioè domande su cose appena dette;
  - `critical_thinking` alto: più obiezioni e approfondimenti ("ma non rischia di…?");
  - `creativity` o `intuition` alte: più esempi e collegamenti;
  - `memory` bassa: ogni tanto chiede una cosa già spiegata qualche minuto prima. Va bene, è realistico, ma con
    moderazione.
- **Recheck:**
  - `memory` alta: riconosce meglio che la domanda ha già avuto risposta (`drop` o `rewrite`);
  - `memory` bassa e `concentration` bassa: tende a `keep` anche se è già stata risposta, e fa la domanda lo
    stesso (succede in aula; il prof risponde "l'abbiamo appena detto").
- **Silenzio:** `motivation` bassa ne aumenta la probabilità.

### 2.4 Cosa NON fare
- Non cambiare `participation_level` né `adapt_enum_from_slider`.
- Non rendere obbligatorio `characteristics`.
- Non toccare `/v2/generate` né altro codice di `feature/study`.
- Non registrare battute nel trascritto: lo fa Unity con `student_said`, come prima.

## 3. Slide caricate dalla home (nessuna modifica al server, solo da sapere)
Ora le slide si scelgono nella **home di Unity**, prima di creare l'aula:
- Unity fa `POST /v2/classroom/lesson?session_id=unity-<argomento>` appena ci sono il PDF e l'argomento. Quando la
  stanza nasce, fa `GET /v2/classroom/lesson/<sid>` e scarica le pagine.
- Se per quell'argomento il server ha già una lezione, la home la mostra ("già caricate") e non ricarica niente.
- Unity fa `DELETE /v2/classroom/<sid>` a inizio lezione per azzerare trascritto e riassunto. **Ho verificato che
  questa DELETE non cancella la lezione:** il PDF caricato dalla home resta. **Non cambiare questo
  comportamento,** altrimenti le slide sparirebbero all'ingresso in aula.
- `GET /v2/classroom/lesson/<sid>` senza lezione deve continuare a dare **404** (`{"error":"no lesson"}`): Unity
  lo usa per tornare alle slide predefinite.
- Facoltativo, solo se ti avanza tempo: una rotta per **togliere** la lezione di una sessione, per esempio
  `DELETE /v2/queue/lesson/<sid>` (sempre sotto `/v2/queue`, non sotto `/v2/classroom/`). Oggi una lezione
  caricata per un argomento non si può più rimuovere. Non è urgente; se la fai, dimmi il contratto.

## 4. Come provare
1. **Test unitari:**
   - validazione di `characteristics`: valido, mancante, una chiave mancante, valore 0 o 6, stringa, float;
   - nei casi non validi la richiesta deve passare come oggi.
2. **Stesso trascritto e stessi 4 tratti, due studenti** che differiscono solo nelle 5 caratteristiche in più:
   - A: `prior_knowledge`, `concentration`, `memory`, `intuition` e `creativity` a 1;
   - B: le stesse a 5.

   Le domande devono essere visibilmente diverse, con 5–10 tentativi a testa. Riportami una tabella come l'ultima
   volta.
3. **Con `SIMLEARN_CHARACTERISTICS=0`:** risposte e formati identici a prima.
4. **Sessioni di prova** con prefisso `unity-test-`, cancellate con DELETE alla fine.

## 5. Cosa mi serve sapere alla fine
- Contratto finale: se `characteristics` resta con questo nome e queste chiavi, e il range.
- Quale strada hai preso per `v2_persona.py` (1, 2 o 3) e con quale accordo con Marco.
- Quali regole della 2.3 hai applicato e con che pesi.
- La tabella del test A/B.
- Branch, commit, file nuovi e righe toccate nei file esistenti.

Grazie! Lato Unity non serve altro: appena il server usa `characteristics`, gli studenti cambiano da soli.
