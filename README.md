# AskMyDocs

[![CI](https://github.com/NicoAlvarez13/askmydocs/actions/workflows/ci.yml/badge.svg)](https://github.com/NicoAlvarez13/askmydocs/actions/workflows/ci.yml)

Ask questions about your own documents and get answers that **cite the exact fragment and page** they come from.
Built with **ASP.NET Core (.NET 10)**, **PostgreSQL + pgvector** and a **local AI model through Ollama**:
documents never leave the computer and there is no cost per question.

The same code works with any OpenAI-compatible provider (OpenAI, Azure OpenAI, Groq...) by changing three settings,
so an organization can start fully local and move to the cloud only if it wants to.

> **Status:** working prototype with unit and integration tests. Not audited for production use.

## Contents

- [How it works](#how-it-works)
- [Features](#features)
- [Getting started](#getting-started)
- [API](#api)
- [Configuration](#configuration)
- [Tests](#tests)
- [Design decisions](#design-decisions)
- [Roadmap](#roadmap)
- [Resumen en español](#resumen-en-español)

## How it works

Retrieval-augmented generation (RAG) in two flows:

```mermaid
flowchart LR
    subgraph Upload
        F[PDF / TXT / MD] --> X[Extract text<br/>page by page]
        X --> C[Split into fragments<br/>~1,200 chars, with overlap]
        C --> E[Embedding model<br/>bge-m3]
        E --> DB[(PostgreSQL<br/>+ pgvector)]
    end
    subgraph Question
        Q[Question] --> QE[Embedding model]
        QE --> S[Nearest fragments<br/>cosine distance]
        DB --> S
        S --> P[Prompt with numbered<br/>fragments and strict rules]
        P --> L[Chat model<br/>Gemma 4 E4B]
        L --> A[Answer with citations 1, 2...]
    end
```

1. **Upload:** the text is extracted page by page, split into overlapping fragments that never cross pages,
   turned into vectors and stored with the document.
2. **Question:** the question becomes a vector, pgvector finds the closest fragments, and the model receives them
   numbered, with instructions to answer only from them and cite each statement as `[n]`.
3. **Answer:** the API returns the text, every fragment consulted (document, page, similarity) and which ones were cited.
   If nothing relevant is found, it answers that the documents do not include the information **without calling the model**.

## Features

- Upload **PDF, TXT and Markdown** files; page numbers are kept for PDF citations.
- **Answers grounded in the documents**, with clickable citations that open the exact fragment.
- **Search all documents or only the selected ones.**
- **Web page included** (no framework, no build step): upload, select documents, chat, see sources.
- **Status check** that tells you if Ollama is running and which models are missing (`ollama pull ...`).
- **Provider-agnostic AI client** over the OpenAI-compatible API, written with plain `HttpClient`.
- Clear errors in Spanish for the end user (unsupported format, scanned PDF without text, AI server off).
- OpenAPI document + Swagger UI, Docker Compose, GitHub Actions.

## Getting started

### 1. Install Ollama and the models (once)

Download Ollama from [ollama.com](https://ollama.com) and run:

```bash
ollama pull gemma4:e4b   # answers (about 6.6 GB; runs on an 8 GB GPU)
ollama pull bge-m3       # embeddings, multilingual
```

### 2. Start the app

Requirements: [Docker Desktop](https://www.docker.com/products/docker-desktop/).

```bash
docker compose up --build
```

Open **http://localhost:5090**, upload a document and ask. The status in the top bar should say the local AI is ready.

Development alternative (needs the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0)):

```bash
docker compose up -d db
dotnet run --project src/AskMyDocs.Api
```

### 3. Try it

- Quick test: upload [`samples/reglamento-mutual-ejemplo.md`](samples/reglamento-mutual-ejemplo.md), a short fictional policy,
  and ask *"¿Qué papeles necesito para pedir un préstamo?"*.
- Real document: download the Argentine Employment Contract Law (*Ley de Contrato de Trabajo*) as PDF from an
  official source and ask *"¿Cuántos días de vacaciones corresponden?"*.

## API

| Method and route | Description |
| --- | --- |
| `GET /api/documents` | Uploaded documents, newest first |
| `POST /api/documents` | Upload a file (`multipart/form-data`, field `file`) |
| `DELETE /api/documents/{id}` | Delete a document and its fragments |
| `POST /api/ask` | `{ "question": "...", "documentIds": [...] }` → answer, sources, model, time |
| `GET /api/status` | AI server reachable? Models installed? |
| `GET /health` | Health check |

Swagger UI at **/swagger**. Ready-made requests in [`requests.http`](requests.http).

Example answer (values are illustrative):

```json
{
  "answer": "Para pedir un préstamo hay que presentar el DNI, los tres últimos recibos de sueldo y una factura de un servicio a nombre del asociado [1].",
  "foundInformation": true,
  "sources": [
    { "number": 1, "documentName": "reglamento-mutual-ejemplo.md", "page": null, "score": 0.71, "cited": true, "excerpt": "Para pedirlo hay que presentar el DNI..." }
  ],
  "model": "gemma4:e4b",
  "elapsedMilliseconds": 4210
}
```

## Configuration

| Setting | Default | Meaning |
| --- | --- | --- |
| `Ai:BaseUrl` | `http://localhost:11434/v1` | Any OpenAI-compatible server |
| `Ai:ApiKey` | `ollama` | Ignored by Ollama, required by cloud providers |
| `Ai:ChatModel` | `gemma4:e4b` | Model that writes the answers |
| `Ai:EmbeddingModel` | `bge-m3` | Model that turns text into vectors |
| `Ai:ReasoningEffort` | `none` | Turns off "thinking" for faster answers; leave empty if the provider rejects it |
| `Ingestion:ChunkSize` / `ChunkOverlap` | 1200 / 200 | Fragment size and overlap, in characters |
| `Ingestion:MaxFileSizeMb` | 25 | Upload limit |
| `Ask:TopK` | 5 | Fragments given to the model |
| `Ask:MinScore` | 0 | Minimum similarity (0 to 1) for a fragment to be used |

Example with OpenAI instead of Ollama: `Ai__BaseUrl=https://api.openai.com/v1`, `Ai__ApiKey=sk-...`,
`Ai__ChatModel=gpt-4o-mini`, `Ai__EmbeddingModel=text-embedding-3-small`, `Ai__ReasoningEffort=`.

## Tests

```bash
dotnet test
```

- **Unit tests:** fragment splitting (sizes, sentence boundaries, overlap, pages), prompt and citation parsing,
  the upload and question services with fakes, and the AI client against a fake HTTP server
  (request format, error messages, missing models).
- **Integration tests:** the real API with a real PostgreSQL + pgvector in Docker (Testcontainers). The AI models
  are replaced by deterministic fakes, so the tests run anywhere, without Ollama, and always give the same result.

## Design decisions

- **Local first.** Ollama runs the models on the user's machine: private documents, no per-question cost,
  works offline. The OpenAI-compatible protocol keeps the door open to cloud providers.
- **Answers must be traceable.** Fragments are numbered in the prompt, the model must cite them, and the API
  reports which were cited. When retrieval finds nothing, the model is not called at all.
- **Fragments never cross pages**, so a citation always points to one page. Overlap between fragments keeps
  ideas that fall on a boundary searchable.
- **The embedding model is stored with each document.** Vectors from different models are not comparable,
  so search only uses documents indexed with the current model, and the page warns about the others.
- **PostgreSQL + pgvector instead of a separate vector database:** one database for documents and vectors,
  exact cosine search (fast for thousands of fragments), with room for an HNSW index later.
- **Core without dependencies.** Splitting, prompting and the use cases live in a project with no packages,
  tested with in-memory fakes.

## Roadmap

- Streaming answers token by token
- Background indexing with progress for very large files
- OCR for scanned PDFs
- Hybrid search (keywords + vectors) and re-ranking
- Users and per-organization document spaces

## Resumen en español

**AskMyDocs** es un asistente que responde preguntas sobre tus propios documentos (PDF, TXT o Markdown) y cita
el fragmento y la página de donde sale cada dato. Usa un modelo de IA que corre en la misma computadora con Ollama,
así que los documentos no salen de ahí y no hay costo por consulta. Está pensado como prototipo para organizaciones
como mutuales, cooperativas o estudios que quieran consultar reglamentos, manuales o normativa.

Para probarlo: instalá Ollama, corré `ollama pull gemma4:e4b` y `ollama pull bge-m3`, después
`docker compose up --build` y abrí http://localhost:5090.

## Author

**Nicolás Alvarez**, software developer from Córdoba, Argentina.
[LinkedIn](https://www.linkedin.com/in/nicol%C3%A1s-alvarez-740001324) · [GitHub](https://github.com/NicoAlvarez13)

## License

[MIT](LICENSE)
