# Menlo Home Management Application

An AI-enhanced household management application, built for one South African household. See the [Product Vision](docs/explanations/product-vision.md) for what it does.

## 🎯 Core Philosophy

This application follows a **"Blueberry Muffin" approach** to AI integration - where AI agents are embedded seamlessly throughout existing workflows rather than existing as separate features.
The goal is to preserve natural family workflows (especially handwritten planning lists) while adding intelligent automation behind the scenes.

## 🏗️ Architecture

The architecture is document in full in the [Architecture Document](docs/explanations/architecture-document.md).

In summary it is a **Hybrid Cloud-Local Design** optimized for cost-conscious experimentation:

- **Frontend**: HTML rendered by the API with Razor components and htmx
- **Backend**: .NET Core API on an Oracle Cloud free-tier Arm VM via Cloudflare Tunnel
- **Database**: PostgreSQL on the same VM
- **AI**: Local llama.cpp serving Qwen3.5-4B (privacy-first)
- **Model**: Vertical slice architecture with a rich Domain Model

## 🤖 AI Integration Approach

- **Embedded Intelligence**: AI woven into features, not standalone tools
- **Natural Workflow Preservation**: Enhances existing habits rather than replacing them
- **Privacy-First**: All AI processing happens locally
- **Correction-Based Learning**: Improves through user feedback

## 👥 Family-Centric Design

Built around the **CFO-COO Dynamic**:

- **CFO Role**: Strategic financial analysis, budget variance, rental ROI
- **COO Role**: Operational planning, scheduling, resource coordination

## 📚 Documentation

### Essential Reads

- **[Product Vision](docs/explanations/product-vision.md)** - What Menlo does: its features, capabilities and principles
- **[Concepts & Terminology Guide](docs/explanations/concepts-and-terminology.md)** - Core philosophy and design patterns
- **[Architecture Decision Record](docs/decisions/adr-001-hosting-strategy.md)** - Hosting strategy analysis
- **[C4 Diagrams](docs/diagrams)** - System architecture visualization

### Quick Start

Ready to begin development? Follow these paths based on your focus:

#### **🚀 Development Roadmaps**

- **[Menlo Roadmap](https://github.com/users/DigiBanks99/projects/2)** - GitHub Project tracking requirements, specs and tasks by phase and status

#### **🔧 Development Environment**

- Windows 10 development machine with Docker Desktop
- .NET 11.0 with clean architecture patterns
- Docker stack: PostgreSQL + llama.cpp for local AI
- Test-driven development: Unit → Integration → API testing
- The API renders the UI, so local web development runs through the Menlo API URL from Aspire. There is no Node toolchain
- Every UI component is shown at `/design` when running locally
- Enable the format-on-commit hook once per clone with `git config core.hooksPath .githooks`

## 🛠️ Technology Stack

- **Frontend**: Razor components, htmx and Menlo's own design system (Catppuccin Latte and Mocha)
- **Backend**: .NET Core, Entity Framework Core
- **Database**: PostgreSQL
- **AI Framework**: Microsoft Agent Framework + llama.cpp (Qwen3.5-4B)
- **Hosting**: Single ASP.NET Core container image serving both the API and the UI
- **Infrastructure**: An Oracle Cloud free-tier Arm VM ([ADR-010](docs/decisions/adr-010-oracle-cloud-free-tier-vm.md))

## 🔑 Key Features

- **Handwritten List Interpretation**: Photo capture → AI analysis → budget impact
- **Smart Transaction Categorization**: AI learns from corrections
- **Budget-Aware Scheduling**: Event planning considers financial implications
- **Rental Income Analysis**: AI-enhanced ROI calculations (on-request)
- **Family Coordination**: Cross-domain contextual intelligence
