using System.Text;
using System.Text.RegularExpressions;
using Anthropic.Models.Messages;
using UnrealAgent.Backend.Agent;
using UnrealAgent.Backend.Auth;
using UnrealAgent.Backend.Chat;
using UnrealAgent.Backend.Command.Attributes;
using UnrealAgent.Backend.Core;
using UnrealAgent.Backend.Model.Models;

namespace UnrealAgent.Backend.Command.Commands;

/// <summary>
/// 대화 히스토리를 Claude API로 요약하여 컨텍스트 윈도우를 확보하는 슬래시 커맨드입니다.
/// </summary>
/// 구현 사항을보면 먼저 LLM에게 요약을 시킨 뒤 clear명령으로 히스토리를 전부 날린 뒤 컨텐스트 윈도우에 요약본만 남겨두는거임
/// 이걸 구현하다보면 LLM도 단계별로 수행할수가 있다... 프롬프트를 통해서
[AgentCommand("/compact", "컨텍스트를 요약하여 압축합니다. 지시사항을 추가할 수 있습니다", icon: "compress")]
public partial class CompactCommand(AuthConfig Auth) : IAgentCommand
{
    /// <summary>요약 결과에서 summary 태그 내용을 추출하는 정규식입니다.</summary>
    [GeneratedRegex(@"<summary>(.*?)</summary>", RegexOptions.Singleline)]
    private static partial Regex SummaryTagRegex();
    
    public async IAsyncEnumerable<ChatEvent> ExecuteAsync(string[] Args, AgentSession Session)
    {
        yield return new ChatEvent.System("컨텍스트 윈도우를 요약 하고 있습니다.");
        
        //사용자 추가 요청 사항을 파싱
        string? CustomInstruction = Args.Length > 0 ? string.Join(' ', Args) : null;
        string? Summary = await SummarizeAsync(Session.Conversation, CustomInstruction);
        
        if (Summary is null)
        {
            yield return new ChatEvent.System("요약에 실패했습니다.");
            yield break;
        }
        
        Session.Conversation.Compact(Summary);
        
        yield return new ChatEvent.Command("clear","");
    }

    /// <summary>
    /// 대화 히스토리를 원본 메시지 구조 그대로 Claude API에 보내 요약합니다.
    /// </summary>
    private async Task<string?> SummarizeAsync(Conversation.Conversation Conversation, string? CustomInstruction)
    {
        if (Auth.Client is null)
            return null;
        
        string Suffix = string.IsNullOrEmpty(CustomInstruction)
            ? ""
            : $"\n\nAdditional Instructions:\n{CustomInstruction}";
        
        // 원본 메시지 구조를 그대로 사용하고, 마지막에 요약 요청을 추가합니다.
        List<MessageParam> Messages = Conversation.ToAnthropicMessages();
        Messages.Add(new MessageParam
        {
            Role = Role.User,
            Content = SummaryPrompt + Suffix
        });
        
        // Opus 4.6모델에게 요약 요청
        // 양이 많고 요약하는건 상당히 토큰을 많이 쓰기 때문에 성능 높은 모델을 쓴다 
        Message Response = await Auth.Client.Messages.Create(new MessageCreateParams
        {
            Model = Opus46.ModelId,
            MaxTokens = 40000,
            System = new List<TextBlockParam>
            {
                new() { Text = "You are a helpful AI assistant tasked with summarizing conversations."}
            },
            Messages = Messages,
            Thinking = new ThinkingConfigAdaptive(),
            OutputConfig = new OutputConfig()
            {
                Effort = Effort.High
            }
        });
        
        // 결과 텍스트 가져옴
        string ResponseText = ExtractText(Response.Content);
        
        if (string.IsNullOrWhiteSpace(ResponseText))
            return null;
        
        // Summary 안의 내용만 가져옴
        Match Match = SummaryTagRegex().Match(ResponseText);
        return Match.Success ? Match.Groups[1].Value.Trim() : ResponseText.Trim();
    }
    
    /// <summary>응답 ContentBlock 목록에서 텍스트를 추출합니다.</summary>
    private static string ExtractText(IReadOnlyList<ContentBlock> Content)
    {
        StringBuilder Sb = new();
        
        foreach (ContentBlock ContentBlock in Content)
        {
            if (ContentBlock.TryPickText(out TextBlock? TextBlock))
                Sb.Append(TextBlock.Text);
        }
        
        return Sb.ToString();
    }
    
    /// <summary>요약 요청 프롬프트입니다.</summary>
    private const string SummaryPrompt = """
        You have been working on a task in an Unreal Engine project but have not yet completed it.
        Write a continuation summary that will allow you (or another instance of yourself)
        to resume work efficiently in a future context window where the conversation history
        will be replaced with this summary.

        Before providing your final summary, wrap your analysis in <analysis> tags to organize
        your thoughts. Chronologically analyze each part of the conversation, identifying:
        - The user's explicit requests and intents
        - Key decisions, technical concepts and patterns
        - Actions performed in the Unreal Editor
        - Errors encountered and how they were fixed
        - User feedback, especially corrections or "do it differently" instructions

        Then provide your summary in <summary></summary> tags with these sections:

        1. Primary Request and Intent — The user's core request, success criteria, and constraints
        2. Key Technical Concepts — Technologies, frameworks, Unreal Engine APIs, and patterns discussed
        3. Work Performed — Actions performed in the Unreal Editor
           (actor creation/modification, Blueprint changes, material setup, property changes, etc.)
        4. Errors and Fixes — Errors encountered, how they were fixed, and user corrections.
           Note what approaches failed and should not be tried again
        5. All User Messages — List ALL non-tool-result user messages to preserve intent and feedback
        6. Pending Tasks — Remaining tasks explicitly requested by the user
        7. Current Work — What was being worked on immediately before this summary, in detail
        8. Next Step — The immediate next action, with direct quotes from the most recent conversation.
           Only include if directly in line with the user's most recent request

        Be thorough — include specific details that would prevent duplicate work or repeated mistakes.

        IMPORTANT: Do NOT use any tools. You MUST respond with ONLY the <analysis> and <summary>
        blocks as your text output. If Additional Instructions are provided below, prioritize them
        when creating the summary.
        """;
}
/*
 당신은 Unreal Engine 프로젝트의 한 작업을 진행 중이지만 아직 완료하지 못했습니다.
   미래의 대화 기록이 이 요약으로 대체될 상황에서 효율적으로 작업을 재개할 수 있도록 
   하는 연속 요약을 작성하세요.
   
   최종 요약을 제공하기 전에 분석을 <analysis> 태그로 감싸서 생각을 정리하세요.
   대화의 각 부분을 시간순으로 분석하여 다음을 파악하세요:
   - 사용자의 명시적 요청과 의도
   - 핵심 결정, 기술 개념 및 패턴
   - Unreal Editor에서 수행한 작업
   - 발생한 오류와 해결 방법
   //보통 LLM이 제대로 처리못했을때 사용자가 피드백을 남기겠지
   //User feedback, especially corrections or "do it differently" instructions
   - 사용자 피드백, 특히 수정 사항이나 "다르게 해달라"는 지시
   
   그런 다음 <summary></summary> 태그로 다음 섹션을 포함한 요약을 제공하세요:
   
   1. 주요 요청 및 의도 — 사용자의 핵심 요청, 성공 기준, 제약 조건
   2. 핵심 기술 개념 — 논의된 기술, 프레임워크, Unreal Engine API 및 패턴
   3. 수행한 작업 — Unreal Editor에서 수행한 작업
      (액터 생성/수정, 블루프린트 변경, 머티리얼 설정, 속성 변경 등)
   4. 오류 및 수정 — 발생한 오류, 해결 방법, 사용자 수정 사항.
      실패한 접근 방식과 다시 시도하면 안 되는 방법을 기록하세요.
   5. 모든 사용자 메시지 — 의도와 피드백을 보존하기 위해 모든 도구 결과가 아닌 사용자 메시지를 나열하세요.
   6. 미해결 작업 — 사용자가 명시적으로 요청한 남은 작업
   7. 현재 작업 — 이 요약 직전에 진행 중이던 작업, 상세히
   8. 다음 단계 — 가장 최근의 대화에서 직접 인용한 직후 다음 조치.
      사용자의 가장 최근 요청과 직접 일치하는 경우에만 포함하세요.
   
   철저히 작성하세요 — 중복 작업이나 반복된 실수를 방지하기 위한 구체적인 세부 정보를 포함하세요.
   
   중요: 도구를 사용하지 마세요. <analysis> 및 <summary> 블록만을 텍스트 출력으로 
   응답해야 합니다. 아래에 추가 지침이 제공된 경우, 요약을 작성할 때 이를 우선시하세요.
 */