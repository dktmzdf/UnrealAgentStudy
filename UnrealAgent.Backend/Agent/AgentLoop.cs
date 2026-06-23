using System.Runtime.CompilerServices;
using Anthropic.Models.Messages;
using UnrealAgent.Backend.Auth;
using UnrealAgent.Backend.Chat;
using UnrealAgent.Backend.Conversation;
using UnrealAgent.Backend.Core;
using UnrealAgent.Backend.Prompt;
using UnrealAgent.Backend.Security;
using UnrealAgent.Backend.Token;
using UnrealAgent.Backend.Tool;
using Block = UnrealAgent.Backend.Core.Block;

namespace UnrealAgent.Backend.Agent;

/// <summary>
/// 에이전트 루프입니다.
/// Claude API 스트리밍 → 도구 실행을 반복하며, 모든 지능은 모델에 위임합니다.
/// </summary>
public sealed class AgentLoop(PromptBuilder PromptBuilder, ToolExecutor ToolExecutor, AuthConfig Auth, TokenTracker TokenTracker)
{
    /// <summary>
    /// 사용자 메시지 1건에 대한 에이전트 루프를 실행합니다.
    /// 호출 1회가 MessageSpan 1개에 대응하며, 모델이 도구를 사용할 때마다 내부에서 API를 반복 호출합니다.
    /// </summary>
    public async IAsyncEnumerable<ChatEvent> RunAsync(UserInput Input, AgentSession Session, [EnumeratorCancellation] CancellationToken Ct = default)
    {
        // 시스템 프롬프트/도구 스키마의 고정 토큰을 측정합니다.
        // 대화 전에 시작함
        //그냥 클로드도 대화 시작 전에는 제대로 측정이 안되다가 대화 한번이라도하면 토큰 측정이 되는데 아래 처럼 함수가 호출이 안되서 그런듯
        await TokenTracker.MeasureAsync();
        
        // 대화 히스토리에 사용자 입력 추가
        MessageSpan CurrentMessageSpan = Session.Conversation.AddMessageSpan(Input);
        
        // 에이전트 루프: 도구 실행이 필요하면 API를 반복 호출
        while (true)
        {
            // API 요청 파라미터 구성
            MessageCreateParams Parameters = PromptBuilder.Build(Session);

            // 스트리밍 응답 수신 및 출력
            ApiStreamSpan ApiStreamSpan = new ApiStreamSpan();
            //UI에 조금씩 조금씩 보이는 방식으로 할려고 CreateStreaming방식을 취함
            await foreach (RawMessageStreamEvent Event in Auth.Client!.Messages.CreateStreaming(Parameters))
            {
                
                if (ApiStreamSpan.Process(Event) is { } Evt)
                {
                    yield return Evt;
                }
            }

            // 완료된 응답을 대화 히스토리에 저장
            switch (ApiStreamSpan.Complete())
            {
                // 정상적으로 완료된 경우
                case ApiStreamSpan.Result.EndSpan { CompletedSpan: { } AssistantSpan }:
                {
                    CurrentMessageSpan.AssistantSpans.Add(AssistantSpan);

                    yield return new ChatEvent.Done();
                    //정상 처리된경우 루프를 벗어남
                    //반대로 말하잔면 도구 사용이나 비정상 종료일경우 계속 루프 반복됨
                    yield break;
                }

                // 도구 결과를 포함하여 다음 API 호출로 이어감
                case ApiStreamSpan.Result.ExecuteTools { CompletedSpan: { } AssistantSpan, ToolCalls: { } ToolCalls }:
                {
                    CurrentMessageSpan.AssistantSpans.Add(AssistantSpan);

                    // 클로드는 에이전트가 알아서 도구 허락맡도록 설계딤 토크도 안먹어서 좋음
                    // 권한 → 실행
                    foreach (Block.ToolUse ToolCall in ToolCalls)
                    {
                        // 권한 확인
                        ToolPermission Permission = await Session.PermissionEngine.GetPermissionAsync(ToolCall, Session.Mode);
                        
                        // 사용자에게 권한 요청
                        if (Permission == ToolPermission.Ask)
                        {
                            //요청을 보냄
                            ChatEvent.ToolPermissionRequest PermissionRequest = new(ToolCall.Id, ToolCall.Name, ToolCall.InputJson);
                            yield return PermissionRequest;
                            
                            // UI에서 권한을 선택하기전까지 대기
                            ToolPermission Result = await PermissionRequest.Tcs.Task.WaitAsync(Ct);

                            // 도구 거부 처리
                            if (Result == ToolPermission.Deny)
                            {
                                string DenyMsg = $"User denied execution of tool '{ToolCall.Name}'.";
                                AssistantSpan.ToolExecutions.Add(new AssistantSpan.ToolExecution(ToolCall.Id, ToolCall.Name, DenyMsg, bIsError: true));
                                
                                yield return new ChatEvent.ToolEnd(ToolCall.Id, ToolCall.Name, DenyMsg);
                                continue;
                            }
                            
                            // AlwaysAllow인 경우 권한 엔진에 영구 등록합니다.
                            if (Result == ToolPermission.AlwaysAllow)
                                Session.PermissionEngine.Allow(ToolCall.Name);
                        }
                        
                        // 도구 실행
                        //어떤 도구가 시작헀는지만 판단 및 실행
                        await foreach (ChatEvent Evt in ToolExecutor.ExecuteAsync(ToolCall, AssistantSpan, Session))
                        {
                            yield return Evt;
                        }
                    }
                    
                    break;
                }

                // 잘린 응답을 이어서 생성
                //또는  //LLM 서버에 문제가 있을경우 재실행할려고함;;
                case ApiStreamSpan.Result.Continue { CompletedSpan: { } AssistantSpan }:
                {
                    CurrentMessageSpan.AssistantSpans.Add(AssistantSpan);
                    break;
                }
            }
        }
    }
}
