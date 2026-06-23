using Anthropic.Models.Messages;

using UnrealAgent.Backend.Auth;
using UnrealAgent.Backend.Model;
using UnrealAgent.Backend.Prompt;
using UnrealAgent.Backend.Tool;

namespace UnrealAgent.Backend.Token;

/// <summary>
/// 시스템 프롬프트와 도구 정의의 고정 토큰을 측정하고 캐싱합니다.
/// 모델별로 캐싱하여 모델 전환 시에도 안전합니다.
/// </summary>
/// 참고로 완벽하게 토큰 사용량을 추적하는건 불가능함드
/// LLM에서도 완전히 사용량 추적이 불가능해서...
/// 계산방식이 뭔가 더러워...
public class TokenTracker(AuthConfig Auth, PromptBuilder PromptBuilder, ToolRegistry ToolRegistry, ModelSettings ModelSettings)
{
    /// <summary>고정 토큰 측정값입니다.</summary>
    /// 왜 고정 토큰을 먼저 계산을 하냐면 토큰계산 방식이 생각보다 비용을 많이 잡아먹기 때문에 미리 계산을 해줌
    /// 아래 고정토큰 계산인 MeasureAsync을 보면 안다
    public sealed record FixedTokens(long SystemPrompt, long UnrealAgentMd, long Skills, long Tools);
    
    /// <summary>현재 고정 토큰 측정값입니다.</summary>
    public FixedTokens? Fixed { get; private set; }
    
    /// <summary>
    /// 카테고리별 컨텍스트 사용량을 계산합니다.
    /// </summary>
    /// 얼마냐 썼냐?...
    public TokenUsage GetTokenUsage(long ContextTokens)
    {
        long SystemTokens = Fixed?.SystemPrompt ?? 0;
        long UnrealAgentMdTokens = Fixed?.UnrealAgentMd ?? 0;
        long SkillTokens = Fixed?.Skills ?? 0;
        long Tools = Fixed?.Tools ?? 0;
        //아래 계산식을 보면 알곘지만 고정되어있는 토큰 계산 하는 방식도 죄다 고정된 스트링이 얼마나 되는지 계산하는 방식이라 유동적인 메세지 전체를 계산하는건 엄청 힘듬
        //따라서 우리는 전체 얼마나 썼는지 확인하고 고정토큰을 뺴는 방식을 쓸가임
        long Messages = Math.Max(0, ContextTokens - SystemTokens - UnrealAgentMdTokens - SkillTokens - Tools);

        return new TokenUsage(SystemTokens, UnrealAgentMdTokens, SkillTokens, Tools, Messages, ModelSettings.ContextWindow);
    }

    /// <summary>Count Tokens API로 고정 토큰을 측정합니다.</summary>
    public async Task MeasureAsync()
    {
        if (Auth.Client is null || Fixed is not null)
        {
            return;
        }

        //왜 더미 메세지를 넣냐면 안넣으면 추적자체가 무시되어버림 왜인지는 LLM만든놈에게 가서 따져라
        List<MessageParam> DummyMessages =
        [
            new() {Role = Role.User, Content = "."}
        ];

        // 1) 기준선: 더미 메시지만 포함합니다.
        MessageTokensCount Baseline = await Auth.Client.Messages.CountTokens(new MessageCountTokensParams
        {
            Model = ModelSettings.Model,
            Messages = DummyMessages
        });

        // 2) 시스템 프롬프트만 (UnrealAgentMd, Skills 제외)
        MessageTokensCount SystemOnly = await Auth.Client.Messages.CountTokens(new MessageCountTokensParams
        {
            Model = ModelSettings.Model,
            Messages = DummyMessages,
            System = PromptBuilder.BuildWithout(PromptBuilder.Section.UnrealAgentMd | PromptBuilder.Section.Skills)
        });

        // 3) UnrealAgent.md만
        MessageTokensCount MdOnly = await Auth.Client.Messages.CountTokens(new MessageCountTokensParams
        {
            Model = ModelSettings.Model,
            Messages = DummyMessages,
            System = PromptBuilder.BuildOnly(PromptBuilder.Section.UnrealAgentMd)
        });

        // 4) Skills만
        MessageTokensCount SkillsOnly = await Auth.Client.Messages.CountTokens(new MessageCountTokensParams
        {
            Model = ModelSettings.Model,
            Messages = DummyMessages,
            System = PromptBuilder.BuildOnly(PromptBuilder.Section.Skills)
        });

        // 5) 도구만
        MessageTokensCount ToolsOnly = await Auth.Client.Messages.CountTokens(new MessageCountTokensParams
        {
            Model = ModelSettings.Model,
            Messages = DummyMessages,
            Tools = ToolRegistry.GetAllSchemas().Select(S => (MessageCountTokensTool) S).ToList()
        });

        //계산 더럽네
        Fixed = new FixedTokens(
            SystemPrompt: SystemOnly.InputTokens - Baseline.InputTokens,
            UnrealAgentMd: MdOnly.InputTokens - Baseline.InputTokens,
            Skills: SkillsOnly.InputTokens - Baseline.InputTokens,
            Tools: ToolsOnly.InputTokens - Baseline.InputTokens);
    }
}