# Home Management Application - Component Diagram

This diagram shows the internal architecture of the Menlo Home Management Application, illustrating how the system is organized into components within a hybrid cloud-local architecture.

```mermaid
graph TB
    %% Cloudflare Edge
    subgraph CloudflareEdge["🌐 Cloudflare Edge"]
        CFTunnel[🔒 Cloudflare Tunnel<br/>Cloudflared<br/>Secure tunnel to the production VM<br/>without open ports]
    end
    
    %% Production VM
    subgraph ProductionVM["🖥️ Production VM"]
        %% API Host
        APIHost[🌐 API Host<br/>ASP.NET Core Minimal APIs<br/>Hosts feature endpoints with<br/>authentication middleware]
        SPA[📱 Web UI<br/>HTML rendered by the API Host<br/>Razor components and htmx<br/>same origin]
        
        %% Budget Feature
        subgraph BudgetFeature["💰 Budget Management Feature"]
            BudgetEndpoints[🔗 Budget Endpoints<br/>Minimal API<br/>Budget CRUD, analysis,<br/>and reporting endpoints]
            BudgetHandlers[⚙️ Budget Handlers<br/>Command/Query handlers<br/>for budget operations]
            BudgetModels[📋 Budget Models<br/>C# Records<br/>Budget entities with unified<br/>income/expense hierarchy]
            BudgetRepository[💾 Budget Repository<br/>EF Core<br/>Budget data access for<br/>years, categories and lines]
            BudgetAnalyser[🤖 Budget Analyser<br/>AI-enhanced spending<br/>analysis and variance detection]
            TransactionCategorizer[🏷️ Transaction Categorizer<br/>AI-powered mapping to<br/>hierarchical budget categories]
            RentalCostAnalyser[🏠 Rental Cost Analyser<br/>Extracts rental-attributable<br/>costs for tax reporting]
        end
        
        %% Planning Feature  
        subgraph PlanningFeature["📝 Planning & Inventory Management"]
            PlanningEndpoints[🔗 Planning Endpoints<br/>List creation, AI planning,<br/>pantry management, handwriting<br/>recognition endpoints]
            PlanningHandlers[⚙️ Planning Handlers<br/>Command/Query handlers for<br/>planning and inventory operations]
            PlanningModels[📋 Planning Models<br/>C# Records with inheritance<br/>hierarchy Basic, Pantry, Maintenance<br/>planning items, recipes, meal plans]
            PlanningRepository[💾 Planning Repository<br/>EF Core<br/>Planning and inventory<br/>data access and persistence]
            ListInterpreter[📷 List Interpreter<br/>AI-powered handwriting<br/>recognition creating appropriate<br/>planning item types]
            BudgetImpactAnalyser[💵 Budget Impact Analyser<br/>AI analysis of planning list<br/>impact on budget for all<br/>planning item types]
            PantryOptimizer[🥫 Pantry Optimizer<br/>Suggests meals and generates<br/>PantryPlanningItem based on<br/>inventory and expiration dates]
            ShoppingListGenerator[🛒 Shopping List Generator<br/>Creates shopping lists with<br/>PantryPlanningItem from meal<br/>plans and pantry gaps]
        end
        
        %% Financial Feature
        subgraph FinancialFeature["💳 Financial Management"]
            FinancialEndpoints[🔗 Financial Endpoints<br/>Transaction import, income<br/>tracking, reconciliation,<br/>and reporting endpoints]
            FinancialHandlers[⚙️ Financial Handlers<br/>Command/Query handlers<br/>for financial operations]
            FinancialModels[📋 Financial Models<br/>C# Records<br/>Financial entities, transactions,<br/>accounts, and income sources]
            FinancialRepository[💾 Financial Repository<br/>EF Core<br/>Financial data access<br/>and persistence]
            ImportProcessor[📥 Import Processor<br/>Processes CSV bank statements<br/>with intelligent parsing<br/>and validation]
            DuplicateDetector[🔍 Duplicate Detector<br/>Identifies potential duplicate<br/>transactions across imports<br/>and manual entries]
            AttributionSuggester[🎯 Attribution Suggester<br/>Smart personal vs rental and<br/>family member attribution<br/>suggestions]
            ReconciliationMatcher[🔗 Reconciliation Matcher<br/>Matches transactions against<br/>budget lines and<br/>planning items]
        end
        
        %% Household Feature
        subgraph HouseholdFeature["🏡 Household Management"]
            HouseholdEndpoints[🔗 Household Endpoints<br/>Family management, appliance<br/>registry, SA utility tracking,<br/>and rental attribution endpoints]
            HouseholdHandlers[⚙️ Household Handlers<br/>Command/Query handlers for<br/>household and utility operations]
            HouseholdModels[📋 Household Models<br/>C# Records<br/>Household entities: family,<br/>appliances, utilities]
            HouseholdRepository[💾 Household Repository<br/>EF Core<br/>Household and utility<br/>data access and persistence]
            UtilityOptimizer[⚡ Utility Optimizer<br/>SA utility efficiency tracking<br/>and optimization recommendations]
            RentalAttributionAnalyser[🏠 Rental Attribution Analyser<br/>Analyses utility bill changes<br/>for rental vs house attribution]
        end
        
        %% Event Feature
        subgraph EventFeature["📅 Event Management"]
            EventEndpoints[🔗 Event Endpoints<br/>Calendar events and<br/>smart scheduling endpoints]
            EventHandlers[⚙️ Event Handlers<br/>Command/Query handlers<br/>for event operations]
            EventModels[📋 Event Models<br/>C# Records<br/>Event entities and<br/>scheduling logic]
            EventRepository[💾 Event Repository<br/>EF Core<br/>Event data access<br/>and persistence]
            SmartScheduler[🤖 Smart Scheduler<br/>AI-powered conflict detection<br/>and budget-aware scheduling]
        end
        
        %% AI Orchestration
        subgraph AIOrchestration["🧠 AI Orchestration Layer"]
            AgentFramework[🔧 Agent Framework<br/>Microsoft Agent Framework<br/>AI agent orchestration<br/>over an OpenAI-compatible endpoint]
            AICoordinator[🎭 AI Coordinator<br/>Coordinates AI tasks<br/>across features]
            LearningEngine[📚 Learning Engine<br/>Learns from user corrections<br/>and improves suggestions]
        end
        
        %% Shared Services
        subgraph SharedServices["🔧 Shared Services"]
            NotificationService[📡 Notification Service<br/>SignalR Hub<br/>Real-time notifications<br/>across features]
            AuthenticationService[🔐 Authentication Service<br/>ASP.NET Identity<br/>JWT token validation<br/>and user management]
        end

        %% Application Layer (Menlo.Application)
        subgraph ApplicationLayer["📦 Menlo.Application"]
            MenloDbContext[🗄️ MenloDbContext<br/>Single EF Core DbContext<br/>Implements all slice interfaces<br/>snake_case naming convention]
            IBudgetContext[📋 IBudgetContext<br/>Slice interface for<br/>Budget bounded context]
            IPlanningContext[📋 IPlanningContext<br/>Slice interface for<br/>Planning bounded context]
            IFinancialContext[📋 IFinancialContext<br/>Slice interface for<br/>Financial bounded context]
            IHouseholdContext[📋 IHouseholdContext<br/>Slice interface for<br/>Household bounded context]
            IEventContext[📋 IEventContext<br/>Slice interface for<br/>Events bounded context]
            IUserContext[📋 IUserContext<br/>Slice interface for<br/>Auth bounded context]
            AuditingInterceptor[🔍 AuditingInterceptor<br/>Auto-populates audit fields<br/>on create/update]
            SoftDeleteInterceptor[🗑️ SoftDeleteInterceptor<br/>Converts deletes to<br/>soft deletes transparently]
        end
        
        %% Database
        Database[(🗃️ PostgreSQL Database<br/>Stores all application data<br/>with EF Core mapping)]
        
        %% llama.cpp Service
        LlamaService[🤖 llama.cpp Server<br/>Local AI inference server<br/>hosting Qwen3.5-4B]
    end
    
    %% External Systems
    FamilyDevices[📱 Family Devices<br/>Phones/Tablets/Laptops<br/>Family members access<br/>the application]
    BankSystem[🏦 Banking System<br/>External<br/>Source of transaction data]
    
    %% Main Flow
    FamilyDevices -->|Loads PWA and calls API<br/>HTTPS| CFTunnel
    CFTunnel -->|Forwards to the VM<br/>Encrypted tunnel| APIHost
    APIHost -->|Renders pages<br/>and fragments| SPA
    
    %% API Host to Features
    APIHost --> BudgetEndpoints
    APIHost --> PlanningEndpoints
    APIHost --> FinancialEndpoints
    APIHost --> HouseholdEndpoints
    APIHost --> EventEndpoints
    
    %% Feature Internal Flows (Budget)
    BudgetEndpoints --> BudgetHandlers
    BudgetHandlers --> BudgetModels
    BudgetHandlers --> IBudgetContext
    BudgetHandlers --> BudgetAnalyser
    BudgetHandlers --> TransactionCategorizer
    BudgetHandlers --> RentalCostAnalyser
    
    %% Feature Internal Flows (Planning)
    PlanningEndpoints --> PlanningHandlers
    PlanningHandlers --> PlanningModels
    PlanningHandlers --> IPlanningContext
    PlanningHandlers --> ListInterpreter
    PlanningHandlers --> BudgetImpactAnalyser
    PlanningHandlers --> PantryOptimizer
    PlanningHandlers --> ShoppingListGenerator
    
    %% Feature Internal Flows (Financial)
    FinancialEndpoints --> FinancialHandlers
    FinancialHandlers --> FinancialModels
    FinancialHandlers --> IFinancialContext
    FinancialHandlers --> ImportProcessor
    FinancialHandlers --> DuplicateDetector
    FinancialHandlers --> AttributionSuggester
    FinancialHandlers --> ReconciliationMatcher
    
    %% Feature Internal Flows (Household)
    HouseholdEndpoints --> HouseholdHandlers
    HouseholdHandlers --> HouseholdModels
    HouseholdHandlers --> IHouseholdContext
    HouseholdHandlers --> UtilityOptimizer
    HouseholdHandlers --> RentalAttributionAnalyser
    
    %% Feature Internal Flows (Event)
    EventEndpoints --> EventHandlers
    EventHandlers --> EventModels
    EventHandlers --> IEventContext
    EventHandlers --> SmartScheduler
    
    %% AI Orchestration
    BudgetAnalyser --> AgentFramework
    TransactionCategorizer --> AgentFramework
    ListInterpreter --> AgentFramework
    BudgetImpactAnalyser --> AgentFramework
    PantryOptimizer --> AgentFramework
    SmartScheduler --> AgentFramework
    UtilityOptimizer --> AgentFramework
    AgentFramework --> AICoordinator
    AICoordinator --> LlamaService
    AICoordinator --> LearningEngine
    
    %% Slice Contexts to MenloDbContext
    IBudgetContext --> MenloDbContext
    IPlanningContext --> MenloDbContext
    IFinancialContext --> MenloDbContext
    IHouseholdContext --> MenloDbContext
    IEventContext --> MenloDbContext
    IUserContext --> MenloDbContext
    
    %% MenloDbContext to Database (with interceptors)
    MenloDbContext --> AuditingInterceptor
    MenloDbContext --> SoftDeleteInterceptor
    MenloDbContext --> Database
    
    %% Shared Services
    BudgetHandlers --> NotificationService
    PlanningHandlers --> NotificationService
    FinancialHandlers --> NotificationService
    HouseholdHandlers --> NotificationService
    EventHandlers --> NotificationService
    APIHost --> AuthenticationService
    
    %% External Integrations
    ImportProcessor --> BankSystem
    NotificationService --> SPA
    
    %% Cross-feature Dependencies (via slice context interfaces)
    BudgetImpactAnalyser --> IBudgetContext
    SmartScheduler --> IBudgetContext
    TransactionCategorizer --> IPlanningContext
    PantryOptimizer --> IPlanningContext
    ShoppingListGenerator --> IPlanningContext
    
    %% Styling
    classDef azureClass fill:#e3f2fd,stroke:#1976d2,stroke-width:2px,color:#000
    classDef cloudflareClass fill:#fff3e0,stroke:#f57c00,stroke-width:2px,color:#000
    classDef apiClass fill:#f3e5f5,stroke:#7b1fa2,stroke-width:2px,color:#000
    classDef budgetClass fill:#e8f5e8,stroke:#388e3c,stroke-width:2px,color:#000
    classDef planningClass fill:#fff8e1,stroke:#f9a825,stroke-width:2px,color:#000
    classDef financialClass fill:#fce4ec,stroke:#c2185b,stroke-width:2px,color:#000
    classDef householdClass fill:#e0f2f1,stroke:#00695c,stroke-width:2px,color:#000
    classDef eventClass fill:#e1f5fe,stroke:#0277bd,stroke-width:2px,color:#000
    classDef aiClass fill:#f1f8e9,stroke:#558b2f,stroke-width:2px,color:#000
    classDef sharedClass fill:#fafafa,stroke:#424242,stroke-width:2px,color:#000
    classDef applicationClass fill:#ede7f6,stroke:#512da8,stroke-width:2px,color:#000
    classDef dbClass fill:#ffebee,stroke:#c62828,stroke-width:3px,color:#000
    classDef externalClass fill:#f5f5f5,stroke:#616161,stroke-width:2px,color:#000
    
    class SPA apiClass
    class CFTunnel cloudflareClass
    class APIHost apiClass
    class BudgetEndpoints,BudgetHandlers,BudgetModels,BudgetAnalyser,TransactionCategorizer,RentalCostAnalyser budgetClass
    class PlanningEndpoints,PlanningHandlers,PlanningModels,ListInterpreter,BudgetImpactAnalyser,PantryOptimizer,ShoppingListGenerator planningClass
    class FinancialEndpoints,FinancialHandlers,FinancialModels,ImportProcessor,DuplicateDetector,AttributionSuggester,ReconciliationMatcher financialClass
    class HouseholdEndpoints,HouseholdHandlers,HouseholdModels,UtilityOptimizer,RentalAttributionAnalyser householdClass
    class EventEndpoints,EventHandlers,EventModels,SmartScheduler eventClass
    class AgentFramework,AICoordinator,LearningEngine,LlamaService aiClass
    class NotificationService,AuthenticationService sharedClass
    class MenloDbContext,IBudgetContext,IPlanningContext,IFinancialContext,IHouseholdContext,IEventContext,IUserContext,AuditingInterceptor,SoftDeleteInterceptor applicationClass
    class Database dbClass
    class FamilyDevices,BankSystem externalClass
```

## Architecture Highlights

### Hybrid Cloud-Local Architecture

- **Frontend**: Rendered by the API and served from the same origin ([ADR-007](../decisions/adr-007-server-rendered-ui.md))
- **Backend**: An Oracle Cloud free-tier Arm VM via Cloudflare Tunnel (no open ports needed)
- **Database**: PostgreSQL with EF Core
- **AI**: Local llama.cpp with Qwen3.5-4B

### Vertical Slice Architecture

Each feature (Budget, Planning, Financial, Household, Event) is organized as a vertical slice containing:

- **Endpoints**: Minimal API controllers
- **Handlers**: Command/Query handlers for business logic
- **Models**: Domain entities as C# records
- **Slice Context Interface**: Focused data access (e.g., `IBudgetContext`)
- **AI Services**: Feature-specific AI capabilities

### Menlo.Application - Persistence Layer

The `Menlo.Application` project provides the unified data access layer:

- **Single MenloDbContext**: Implements all slice context interfaces
- **Slice Context Interfaces**: Per-bounded-context focused interfaces (e.g., `IUserContext`, `IBudgetContext`) enforcing domain boundary access control
- **Interceptors**: `AuditingInterceptor` and `SoftDeleteInterceptor` transparently handle cross-cutting concerns
- **EF Core Conventions**: snake_case naming, strongly typed ID value converters, UTC timestamps
- **Global Query Filters**: Soft-deleted records automatically excluded from standard queries

### AI Integration

- **Agent Framework**: Microsoft's AI orchestration framework
- **Local Processing**: All AI inference via the local llama.cpp server
- **Learning Engine**: Improves from user corrections
- **Cross-Feature AI**: Shared AI coordinator for complex scenarios

### Key Features

#### Planning & Inventory Management

- **Handwritten List Recognition**: AI interprets photos into typed planning items
- **Planning Item Types**: Basic, Pantry, and Maintenance items via inheritance
- **Pantry Management**: Inventory tracking with expiration dates
- **Meal Planning**: Recipe-based meal plans with automatic shopping lists
- **Budget Impact Analysis**: AI predicts budget impact of planning lists

#### Budget Management

- **Being rebuilt**: one budget per calendar year, planned line by line and month by month (see [Requirement: Budgeting](https://github.com/DigiBanks99/menlo/issues/551))
- **Plan and actuals**: the plan changes only by commit; actuals come from recorded payments
- **AI Analysis**: Variance detection and spending insights
- **Rental Cost Extraction**: Automatic tax-deductible expense identification

#### Financial Management

- **CSV Import**: South African bank statement processing
- **AI Categorization**: Smart transaction categorization with learning
- **Attribution**: Personal vs rental and family member splits
- **Reconciliation**: Matches transactions to budget and planning items
- **Duplicate Detection**: Across imports and manual entries

#### Household Management

- **Family Configuration**: Family member and appliance registry
- **SA Utilities**: Prepaid electricity, water readings, municipal billing
- **Rental Attribution**: House vs rental percentage analysis
- **Utility Optimization**: Efficiency tracking and recommendations

#### Event Management

- **Smart Scheduling**: AI conflict detection and optimization
- **Budget Awareness**: Considers budget impact when scheduling
- **Integration**: Events created from planning lists and maintenance needs

### Security & Performance

- **Authentication**: ASP.NET Identity with JWT tokens
- **Real-time**: SignalR for live notifications
- **Privacy**: All AI processing local, no cloud AI costs
- **Resilience**: A data-centre VM with Cloudflare Tunnel reliability
