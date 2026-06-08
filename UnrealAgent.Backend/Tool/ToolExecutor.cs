using System.Runtime.CompilerServices;
using UnrealAgent.Backend.Agent;
using UnrealAgent.Backend.Conversation;
using UnrealAgent.Backend.Core;

namespace UnrealAgent.Backend.Tool;

/// <summary>
/// 도구를 실행하고 결과를 AssistantSpan에 기록합니다.
/// </summary>
/// 우리가 도구를 실행해도 LLM은 도구의 실행결과를 모르기때문에 AssistantSpan에 기록해 실행결과를 알려줘야됨
/// 물런 도구 실행결과는 User에 넣어줘야하지만 우리가 관리할때는 어째든 도구도 LLM의 결과이기때문에 AssistantSpan에 넣어 관리
public sealed class ToolExecutor(ToolRegistry ToolRegistry)
{
    /// <summary>
    /// 도구를 실행하고 결과를 AssistantSpan의 ToolExecutions에 추가합니다.
    /// 도구가 세션 모드를 변경하면 ModeChanged 이벤트를 발행합니다.
    /// </summary>
    public async IAsyncEnumerable<ChatEvent> ExecuteAsync(Block.ToolUse ToolCall,
        AssistantSpan AssistantSpan, AgentSession Session, [EnumeratorCancellation] CancellationToken Ct = default)
    {
        // 도구 시작 알림
        //yield는 이터레이터(iterator)를 직접 구현하지 않고도 값을 하나씩 순차적으로 내보내는 메서드를 만들게 해주는 키워드입니다. yield return과 yield break 두 형태로 씁니다.
        yield return new ChatEvent.ToolStart(ToolCall.Id, ToolCall.Name, ToolCall.InputJson);

        // 도구 실행
        ToolResult Result = await ToolRegistry.ExecuteAsync(ToolCall.Name, ToolCall.InputJson, Session, Ct);

        // 도구 실행 결과 저장
        AssistantSpan.ToolExecution ToolExecution = new AssistantSpan.ToolExecution(ToolCall.Id, ToolCall.Name, Result.Content, !Result.bIsSuccess);
        AssistantSpan.ToolExecutions.Add(ToolExecution);
        
        // 도구 종료 알림
        yield return new ChatEvent.ToolEnd(ToolCall.Id, ToolCall.Name, Result.Content);
    }
}