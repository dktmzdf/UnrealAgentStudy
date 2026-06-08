using Anthropic.Models.Messages;
using Microsoft.Extensions.DependencyInjection;
using UnrealAgent.Backend.Agent;
using UnrealAgent.Backend.Auth;
using UnrealAgent.Backend.Conversation;
using UnrealAgent.Backend.Core;
using UnrealAgent.Backend.Prompt;
using UnrealAgent.Backend.Tool;
using UnrealAgent.Backend.Tool.Tools;

ServiceCollection Services = new ServiceCollection();

// ── Auth 모듈 ──
Services.AddSingleton<AuthConfig>();

// ── Agent 모듈 (에이전트 루프 + 세션) ──
Services.AddSingleton<AgentSession>();

// ── Runtime 모듈 ──
Services.AddSingleton<PromptBuilder>();

// ── Tool 모듈 ──
Services.AddSingleton<ToolRegistry>();

var Provider = Services.BuildServiceProvider();

var Auth = Provider.GetRequiredService<AuthConfig>();
var AgentSession = Provider.GetRequiredService<AgentSession>();
var PromptBuilder = Provider.GetRequiredService<PromptBuilder>();

//한번은 DiscoverTools를 실행해야 프로젝트에 툴을 등록해서 쓸수있음(Assembly는 클래스라고보면됨)
//따라서 툴을 너무 남발해서 만들면 초기에 부하가 너무 심해지니 주의할것
Provider.GetRequiredService<ToolRegistry>().DiscoverTools(typeof(WebSearch).Assembly);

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

    // API 요청 파라미터 구성
    MessageCreateParams Parameters = PromptBuilder.Build(AgentSession);

    // 스트리밍 응답 수신 및 출력
    ApiStreamSpan ApiStreamSpan = new ApiStreamSpan();
    await foreach (RawMessageStreamEvent Event in Auth.Client!.Messages.CreateStreaming(Parameters))
    {
        switch (ApiStreamSpan.Process(Event))
        {
            case ChatEvent.Thinking Think:
                Console.Write(Think.Content);
                break;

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
            break;
        }
    }

    Console.WriteLine();
}
