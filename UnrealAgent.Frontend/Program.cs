using UnrealAgent.Backend.Agent;
using UnrealAgent.Backend.Agent.Middleware;
using UnrealAgent.Backend.Auth;
using UnrealAgent.Backend.Command;
using UnrealAgent.Backend.Command.Commands;
using UnrealAgent.Backend.Mcp;
using UnrealAgent.Backend.Model;
using UnrealAgent.Backend.Model.Models;
using UnrealAgent.Backend.Prompt;
using UnrealAgent.Backend.Skill;
using UnrealAgent.Backend.Token;
using UnrealAgent.Backend.Tool;
using UnrealAgent.Backend.Tool.Tools;
using UnrealAgent.Frontend.Api;
using UnrealAgent.Frontend.Infrastructure;


// ── 커맨드라인 인자에서 포트 파싱 (팀원일 때) ──
int Port = 55558;

for (int i = 0; i < args.Length - 1; i++)
{
    if (args[i] == "--port")
    {
        Port = int.Parse(args[i + 1]);
        break;
    }
}

// ── WebApplicationBuilder (서비스 등록 + 앱 설정을 담는 빌더) 생성 ──
WebApplicationBuilder Builder = WebApplication.CreateBuilder(args);

// ── Kestrel (요청을 받아서 넘겨주는 서버 엔진) 포트 설정 ──
Builder.WebHost.UseUrls($"http://localhost:{Port}");


// ── 정적 웹 자산 강제 로드 ──
Builder.WebHost.UseStaticWebAssets();

// ── Blazor 서비스 등록 (Razor 컴포넌트 + 서버 측 인터랙티브 모드) ──
Builder.Services.AddRazorComponents().AddInteractiveServerComponents();

// ── SignalR 메시지 크기 제한 (이미지 Base64 전송을 위해 30MB로 확장) ──
//이걸 안해주면 이미지 기본적인 크기때문에 입력 자체를 무시해버림(기본 사이즈는 10KB임)
//실제 구현에선 좀 다르게 구현해야됨
Builder.Services.AddSignalR(Options => Options.MaximumReceiveMessageSize = 30 * 1024 * 1024);

// ── HTTP 클라이언트 등록 (외부 API 호출용) ──
Builder.Services.AddHttpClient("OAuth", C => C.Timeout = TimeSpan.FromSeconds(30));
Builder.Services.AddHttpClient("WebFetch");

//여기 싱글톤들은 일단 메모리에 띄워놓는것
//나중에 필요하면 razor에서 [Inject]으로 가져가더라
// ── Auth 모듈 ──
Builder.Services.AddSingleton<AuthConfig>();

// ── Agent 모듈 (에이전트 루프 + 세션) ──
Builder.Services.AddSingleton<AgentSession>();
Builder.Services.AddSingleton<AgentLoop>();

// ── AgentRunner (메시지 큐 + 에이전트 루프 서비스) ──
Builder.Services.AddSingleton<AgentRunner>();
//백그라운드로 돌리기 위해 AddHostedService를 돌려야됨
Builder.Services.AddHostedService(Sp => Sp.GetRequiredService<AgentRunner>());

// ── Runtime 모듈 ──
Builder.Services.AddSingleton<PromptBuilder>();
Builder.Services.AddSingleton<TokenTracker>();

// ── Tool 모듈 ──
Builder.Services.AddSingleton<ToolRegistry>();
Builder.Services.AddSingleton<ToolExecutor>();

// ── Command 모듈 ──
Builder.Services.AddSingleton<CommandRegistry>();

// ── Claude 모델 레지스트리 & 런타임 설정 ──
Builder.Services.AddSingleton<ModelRegistry>();
Builder.Services.AddSingleton<ModelSettings>();

// ── Skill 모듈 ──
Builder.Services.AddSingleton<SkillRegistry>();

// ── Agent 미들웨어 파이프라인 ──
Builder.Services.AddSingleton<SlashCommandMiddleware>();

// 여기까지 서비스 등록 단계. Build() 이후는 미들웨어/라우팅 설정 단계입니다.
WebApplication App = Builder.Build();

// ── 어트리뷰트 기반 자동 스캔 ──
App.Services.GetRequiredService<ToolRegistry>().DiscoverTools(typeof(WebSearch).Assembly);
App.Services.GetRequiredService<ModelRegistry>().DiscoverModels(typeof(Opus46).Assembly);
App.Services.GetRequiredService<CommandRegistry>().DiscoverCommands(typeof(ClearCommand).Assembly);

// ── 스킬 파일시스템 스캔 ──
App.Services.GetRequiredService<SkillRegistry>().DiscoverSkills();

// ── 팀 인자 파싱 (팀원 모드일 때 TeamName, AgentName, ParentPid 설정) ──
App.Services.GetRequiredService<AgentSession>().Team.ParseArgs(args);

// ── 설정 로드 ──
App.Services.GetRequiredService<AuthConfig>().Load();
App.Services.GetRequiredService<ModelSettings>().Load();
// Thread.Sleep(4000);              // 동기, 2초 (스레드 블록)
// ── MCP 서버 연결 + 도구 등록 ──
{
    ToolRegistry Registry = App.Services.GetRequiredService<ToolRegistry>();
    IHttpClientFactory HttpFactory = App.Services.GetRequiredService<IHttpClientFactory>();

    //서버 한개당 클라이언트 한개 생성
    foreach ((string Name, McpServerConfig Config) in McpConfig.Load())
    {
        HttpClient Http = HttpFactory.CreateClient();
        McpClient Client = new(Http, Name, Config.Url);

        try
        {
            await Client.InitializeAsync();

            if (Client.HasTools)
            {
                List<McpToolDefinition> Tools = await Client.ListToolsAsync();
                Registry.RegisterMcpTools(Name, Client, Tools);
            }
        }
        catch (Exception Ex)
        {
            Console.WriteLine($"[MCP] {Name} 연결 d 실패: {Ex.Message}");
        }
    }
}

// ── 팀원 모드: iframe 임베딩 허용 ──
//우리는 로컬에서만 쓸거지요...
if (App.Services.GetRequiredService<AgentSession>().Team.ParentPid is not null)
{
    App.Use(async (HttpContext Context, Func<Task> Next) =>
    {
        Context.Response.OnStarting(() =>
        {
            Context.Response.Headers.Remove("X-Frame-Options");
            Context.Response.Headers["Content-Security-Policy"] = "frame-ancestors http://localhost:*";
            return Task.CompletedTask;
        });
        await Next();
    });
}

// ── 미들웨어 파이프라인 ──
App.UseStaticFiles();
App.UseAntiforgery();

// ── Blazor 엔드포인트 (Razor 컴포넌트 라우팅 + 서버 렌더 모드 적용) ──
App.MapRazorComponents<App>().AddInteractiveServerRenderMode();

// ── 유니티 에디터 채팅 창용 HTTP API ──
App.MapChatApi();

// ── 서버 실행 (요청 수신 대기 시작) - http://localhost:55558/ ──
App.Run();





//옛날 코드
/*
ServiceCollection Services = new ServiceCollection();

//named client를 등록하는 코드다.
//HttpClient를 직접 new 하면 소켓 고갈(socket exhaustion) 문제가 생길 수 있다. 팩토리는 내부 HttpMessageHandler를 풀링·재사용해서 이 문제를 막는다. Named client은 용도별로 다른 설정(헤더, 핸들러, Polly 정책 등)을 분리하고 싶을 때 쓴다.
Services.AddHttpClient("WebFetch");

// ── Auth 모듈 ──
Services.AddSingleton<AuthConfig>();

// ── Agent 모듈 (에이전트 루프 + 세션) ──
Services.AddSingleton<AgentSession>();

// ── Runtime 모듈 ──
Services.AddSingleton<PromptBuilder>();

// ── Tool 모듈 ──
Services.AddSingleton<ToolRegistry>();
Services.AddSingleton<ToolExecutor>();

var Provider = Services.BuildServiceProvider();

var Auth = Provider.GetRequiredService<AuthConfig>();
var AgentSession = Provider.GetRequiredService<AgentSession>();
var PromptBuilder = Provider.GetRequiredService<PromptBuilder>();

//한번은 DiscoverTools를 실행해야 프로젝트에 툴을 등록해서 쓸수있음(Assembly는 클래스라고보면됨)
//따라서 툴을 너무 남발해서 만들면 초기에 부하가 너무 심해지니 주의할것
Provider.GetRequiredService<ToolRegistry>().DiscoverTools(typeof(WebSearch).Assembly);
//도구 실행
var ToolExecutor = Provider.GetRequiredService<ToolExecutor>();

Auth.Load();

if (!Auth.IsApiKeyConfigured())
{
    Console.Write("API Key를 입력하세요: ");
    string? Key = Console.ReadLine();

    if (string.IsNullOrWhiteSpace(Key))
    {
        Console.WriteLine("API Key가 입력되지 않았습니다.");
        return;
    }

    Auth.SetApiKey(Key);
    Console.WriteLine("API Key 저장 완료!");
}

// 대화 루프
while (true)
{
    // 사용자 입력 대기
    Console.Write("\n> ");
    string? Input = Console.ReadLine();

    if (string.IsNullOrWhiteSpace(Input))
        continue;

    if (Input.Equals("exit", StringComparison.OrdinalIgnoreCase))
        break;

    // 대화 히스토리에 사용자 입력 추가
    MessageSpan CurrentMessageSpan = AgentSession.Conversation.AddMessageSpan(Input);

    // 에이전트 루프: 도구 실행이 필요하면 API를 반복 호출
    //도구 사용시 사용자 입력대기로 가버리면 안됨 이상하잖아
    bool bContinue = true;
    while (bContinue)
    {
        // API 요청 파라미터 구성
        MessageCreateParams Parameters = PromptBuilder.Build(AgentSession);

        // 스트리밍 응답 수신 및 출력
        ApiStreamSpan ApiStreamSpan = new ApiStreamSpan();
        await foreach (RawMessageStreamEvent Event in Auth.Client!.Messages.CreateStreaming(Parameters))
        {
            switch (ApiStreamSpan.Process(Event))
            {
                case ChatEvent.Text Txt:
                    Console.Write(Txt.Content);
                    break;
            }
        }
        
        // 완료된 응답을 대화 히스토리에 저장
        switch (ApiStreamSpan.Complete())
        {
            case ApiStreamSpan.Result.EndSpan { CompletedSpan: { } AssistantSpan }:
            {
                CurrentMessageSpan.AssistantSpans.Add(AssistantSpan);
                //도구 사용이 아니면 사용자 입력대기로 감
                bContinue = false;
                
                break;
            }

            case ApiStreamSpan.Result.ExecuteTools { CompletedSpan: { } AssistantSpan, ToolCalls: { } ToolCalls }:
            {
                CurrentMessageSpan.AssistantSpans.Add(AssistantSpan);

                // 도구 실행
                foreach (Block.ToolUse ToolCall in ToolCalls)
                {
                    await foreach (ChatEvent Evt in ToolExecutor.ExecuteAsync(ToolCall, AssistantSpan, AgentSession))
                    {
                        //어떤 도구가 시작헀는지만 판단
                        if (Evt is ChatEvent.ToolStart Tool)
                            Console.WriteLine($"\n-- {Tool.Name} : {Tool.Input} 도구 사용 --");
                    }
                }

                // 도구 결과를 포함하여 다음 API 호출로 이어감
                break;
            }

            //LLM 서버에 문제가 있을경우
            case ApiStreamSpan.Result.Continue { CompletedSpan: { } AssistantSpan }:
            {
                CurrentMessageSpan.AssistantSpans.Add(AssistantSpan);
                
                // 잘린 응답을 이어서 생성
                break;
            }
        }
    }

    Console.WriteLine();
}
*/