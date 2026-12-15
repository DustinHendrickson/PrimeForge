PrimeForge demo
===============

PrimeForge reads what you tell it into a graph of facts. Each fact keeps its source and a confidence score.
It answers questions from those facts, and checks what a language model says against them before
remembering anything.


Start it
--------
Double-click PrimeForge.exe. A console window opens and your browser shows PrimeForge at
http://localhost:5288 (another port if that one is taken; the window says which).

Windows may warn that the app is from an unknown publisher, because this build is not code-signed.
Click "More info", then "Run anyway".

Close the console window to stop PrimeForge. What it learned is saved in the "data" folder beside
PrimeForge.exe (graph.db for facts, molecules.json for verbs you taught), so it is still there next time.
"Start over" in the app wipes the facts. To keep nothing on disk, start it with --PrimeForge:GraphStore=memory.


Try it
------
Besides the chat, the Read tab teaches it from vetted sources such as Simple English Wikipedia, the
Review tab lets you confirm, overrule or undo what it learned, and the Scripts tab teaches it new verbs.

1. Teach it:      Birds can fly. Penguins are birds. Penguins cannot fly. Pingu is a penguin.
2. Ask it:        Can Pingu fly?   Is Pingu a bird?   What is Pingu?
3. Fool it:       switch the speaker to "As the LLM" and type: Pingu can fly.
                  PrimeForge holds the claim back, because memory says otherwise.

The Memory panel lists every fact with its sources. A fact only an LLM stated is weak (0.2) and cannot
outweigh what you said.


Chat with a real model (optional)
---------------------------------
Open Settings and pick who replies:
- Claude: paste an Anthropic API key, or start PrimeForge with ANTHROPIC_API_KEY set. The key stays in
  memory and is sent only to the Anthropic API.
- Ollama: install it from https://ollama.com, run "ollama pull llama3.2", and keep it running.

PrimeForge adds what it remembers to each prompt, then checks each reply sentence by sentence:
contradictions are held back, repeats count as no new evidence, and new claims are kept at low reliability.


More
----
The API explorer is at /swagger on the same address.
Options (append to the command line):  --urls http://localhost:6000   --PrimeForge:OpenBrowser=false
                                       --PrimeForge:DataDirectory=D:\primeforge-data   --PrimeForge:GraphStore=memory
Source: https://github.com/DustinHendrickson/PrimeForge
