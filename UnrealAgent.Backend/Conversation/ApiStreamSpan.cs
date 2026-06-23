using System.Text;
using Anthropic.Models.Messages;
using UnrealAgent.Backend.Core;
using Block = UnrealAgent.Backend.Core.Block;

namespace UnrealAgent.Backend.Conversation;

/// <summary>
/// API 호출 1회의 스트리밍 응답을 파싱하고 누적합니다.
/// Process()로 이벤트를 먹이고, Complete()로 결과를 확정합니다.
/// </summary>
/// AI의 답변 1개를 적절하게 파싱하는 클래스
public sealed class ApiStreamSpan
{
    /// <summary>
    /// API 스트리밍 완료 후 다음 행동을 나타내는 판별 유니온입니다.
    /// AgentLoop에서 패턴 매칭으로 루프를 제어합니다.
    /// </summary>
    /// 응답 조건이 다 달라서 랩핑해줄수 밖에 없음 
    public abstract record Result
    {
        /// <summary>응답/사고가 잘려서 이어서 생성해야 합니다. 도구 실행 없이 다음 API 호출로 이어갑니다.</summary>
        public sealed record Continue(AssistantSpan CompletedSpan) : Result;
        
        /// <summary>도구 실행이 필요합니다. 실행 후 다음 API 호출을 계속합니다.</summary>
        public sealed record ExecuteTools(AssistantSpan CompletedSpan, IReadOnlyList<Block.ToolUse> ToolCalls) : Result;

        /// <summary>대화가 완료되었습니다.</summary>
        public sealed record EndSpan(AssistantSpan CompletedSpan) : Result;
    }
    
    /// <summary>현재 진행 중인 블록의 종류와 상태입니다.</summary>
    private abstract record ActiveBlock
    {
        /// <summary>텍스트 응답 블록입니다.</summary>
        public sealed record Text : ActiveBlock;

        /// <summary>사고 과정(Extended Thinking) 블록입니다.</summary>
        public sealed record Thinking : ActiveBlock;
        
        /// <summary>도구 호출 블록입니다.</summary>
        public sealed record ToolUse(string Id, string Name) : ActiveBlock;
    }
    
    // ── 스트리밍 중 상태 ──

    /// <summary>현재 처리 중인 블록입니다. null이면 블록 사이 유휴 상태입니다.</summary>
    /// 중간에서 이게 어떤 블록인지 알아낼수가 없기때문에 일단 어떤 블록인지 저장해놓음
    private ActiveBlock? CurrentBlock;

    ////////// 이 버퍼들을 저장해놓은 이유는 첫번째로 모든 텍스트라 추론과정을 저장해놔야 원활하게 LLM과 대화할수 있음.
    /// ///// 두번째로는 툴 사용 delta는 따로따로 오기 때문에 저장을 해놔야 툴사용이 가능함
    
    /// <summary>텍스트 델타를 누적하는 버퍼입니다.</summary>
    private readonly StringBuilder TextBuffer = new();

    /// <summary>사고 과정 델타를 누적하는 버퍼입니다.</summary>
    private readonly StringBuilder ThinkingBuffer = new();
    
    /// <summary>사고 블록의 서명입니다. 사고 델타 이후 별도 델타로 도착합니다.</summary>
    /// 클로드가 생각한게 맞다고 하는 인증마크
    private string? ThinkingSignature;
    
    /// <summary>도구 입력 JSON 델타를 누적하는 버퍼입니다.</summary>
    private readonly StringBuilder ToolJsonBuffer = new();

    // ── 턴 완료 후 결과 ──

    /// <summary>메시지 레벨 종료 사유입니다 (EndSpan, ToolUse, PauseTurn 등).</summary>
    public StopReason? FinalStopReason;
    
    /// <summary>완성된 어시스턴트 콘텐츠 블록 목록입니다 (텍스트, 사고, 도구 호출).</summary>
    /// /// 메세지는 여러개의 블록으로 구성되어있기때문에 원활하게 메세지를 사용하기 위해 모든 블록을 저장해놓음
    public IReadOnlyList<Block> Blocks => AssistantBlocks;
    private readonly List<Block> AssistantBlocks = [];
    
    /// <summary>이 턴에서 API에 보낸 입력 토큰 수입니다. 컨텍스트 윈도우 사용량을 나타냅니다.</summary>
    /// 우리가 LLM에서 결과를 받을때마다 LLM에서 토큰을 얼마나 사용했는지 카운터가 들어오니 이걸 받아서 계산하고 저장하는 변수임
    private long InputTokens;
    
    // ── 일반 함수들 ──
    
    /// <summary>
    /// 스트리밍 이벤트 하나를 처리합니다.
    /// 클라이언트에 전달할 ChatEvent가 있으면 반환하고, 없으면 null을 반환합니다.
    /// </summary>
    public ChatEvent? Process(RawMessageStreamEvent Event)
    {
        // 1) 콘텐츠 블록 시작 — text / thinking 블록이 새로 열림
        if (Event.TryPickContentBlockStart(out RawContentBlockStartEvent? StartEvt))
            return ProcessBlockStart(StartEvt);

        // 2) 콘텐츠 블록 델타 — 텍스트 조각이 스트리밍으로 도착
        if (Event.TryPickContentBlockDelta(out RawContentBlockDeltaEvent? DeltaEvt))
            return ProcessDelta(DeltaEvt);

        // 3) 콘텐츠 블록 종료 — 하나의 블록 스트리밍 완료
        if (Event.TryPickContentBlockStop(out RawContentBlockStopEvent? BlockStopEvt))
            return ProcessBlockStop();

        // 4) 메시지 시작 — 응답 전체의 시작, 토큰 사용량(Usage) 등 메타 정보 포함
        if (Event.TryPickStart(out RawMessageStartEvent? StartMsgEvt))
            return ProcessMessageStart(StartMsgEvt);

        // 5) 메시지 델타 — 응답 종료 시점, stop_reason 등 최종 메타 정보 포함
        if (Event.TryPickDelta(out RawMessageDeltaEvent? MsgDelta))
            return ProcessMessageDelta(MsgDelta);

        return null;
    }

    /// <summary>
    /// 메시지 시작 이벤트를 처리합니다.
    /// 캐시 포함 전체 입력 토큰 수를 캡처합니다.
    /// </summary>
    private ChatEvent? ProcessMessageStart(RawMessageStartEvent StartMsgEvt)
    {
        Usage Usg = StartMsgEvt.Message.Usage;
        InputTokens = Usg.InputTokens + (Usg.CacheReadInputTokens ?? 0) + (Usg.CacheCreationInputTokens ?? 0);
        
        return null;
    }
    
    /// <summary>
    /// 메시지 델타 이벤트를 처리합니다.
    /// 종료 사유를 캡처합니다.
    /// </summary>
    private ChatEvent? ProcessMessageDelta(RawMessageDeltaEvent MsgDelta)
    {
        if (MsgDelta.Delta.StopReason is { } Reason)
        //종료이유를 따로저장
            FinalStopReason = Reason;

        return null;
    }

    /// <summary>
    /// 블록 시작 이벤트를 처리합니다.
    /// 블록 종류를 식별하여 CurrentBlock 상태를 설정합니다.
    /// </summary>
    private ChatEvent? ProcessBlockStart(RawContentBlockStartEvent StartEvt)
    {
        if (StartEvt.ContentBlock.TryPickText(out _))
            CurrentBlock = new ActiveBlock.Text();
        
        else if (StartEvt.ContentBlock.TryPickThinking(out _))
            CurrentBlock = new ActiveBlock.Thinking();
        
        else if (StartEvt.ContentBlock.TryPickToolUse(out ToolUseBlock? ToolUse))
            CurrentBlock = new ActiveBlock.ToolUse(ToolUse.ID, ToolUse.Name);
        
        return null;
    }

    /// <summary>
    /// 콘텐츠 블록 델타를 처리합니다.
    /// CurrentBlock 상태에 따라 적절한 버퍼에 누적하고, 텍스트/사고 델타는 ChatEvent로 즉시 반환합니다.
    /// </summary>
    private ChatEvent? ProcessDelta(RawContentBlockDeltaEvent DeltaEvt)
    {
        switch (CurrentBlock)
        {
            case ActiveBlock.Text when DeltaEvt.Delta.TryPickText(out TextDelta? TextDelta):
                TextBuffer.Append(TextDelta.Text);
                return new ChatEvent.Assistant(TextDelta.Text);
            
            case ActiveBlock.Thinking when DeltaEvt.Delta.TryPickThinking(out ThinkingDelta? ThinkingDelta):
                ThinkingBuffer.Append(ThinkingDelta.Thinking);
                return new ChatEvent.Thinking(ThinkingDelta.Thinking);
            
            // Signature 델타는 Thinking 블록 내에서 사고 델타 이후에 도착합니다.
            case ActiveBlock.Thinking when DeltaEvt.Delta.TryPickSignature(out SignatureDelta? SigDelta):
                ThinkingSignature = SigDelta.Signature;
                return null;
            
            case ActiveBlock.ToolUse when DeltaEvt.Delta.TryPickInputJson(out InputJsonDelta? JsonDelta):
                ToolJsonBuffer.Append(JsonDelta.PartialJson);
                return null;
            
            default:
                return null;
        }
    }


    /// <summary>
    /// 블록 종료 이벤트를 처리합니다.
    /// 누적된 버퍼를 확정하여 AssistantBlocks에 도메인 Block으로 추가합니다.
    /// </summary>
    private ChatEvent? ProcessBlockStop()
    {
        switch (CurrentBlock)
        {
            case ActiveBlock.Text:
            {
                if (TextBuffer.Length > 0)
                {
                    AssistantBlocks.Add(new Block.Text(TextBuffer.ToString()));
                    TextBuffer.Clear();
                }
                break;
            }

            case ActiveBlock.Thinking:
            {
                if (ThinkingBuffer.Length > 0)
                {
                    AssistantBlocks.Add(new Block.Thinking(ThinkingBuffer.ToString(), ThinkingSignature));
                    ThinkingBuffer.Clear();
                    ThinkingSignature = null;
                }
                break;
            }
            
            case ActiveBlock.ToolUse { Id: { } Id, Name: { } Name }:
            {
                string InputJson = ToolJsonBuffer.ToString();
                //원래 클로드 정책상 도구 사용 결과는 User에 넣어줘야하는건 맞는데 우리는 도구 사용으로 LLM를 썼기때문에 일단 AssistantBlocks에 박아넣음
                AssistantBlocks.Add(new Block.ToolUse(Id, Name, InputJson));
                ToolJsonBuffer.Clear();
                
                break;
            }
        }
        
        CurrentBlock = null;
        return null;
    }
    
    
    /// <summary>
    /// 스트리밍을 완료하고 AssistantSpan을 생성합니다.
    /// 반환값으로 다음 행동(도구 실행, 이어서 호출, 종료)을 결정합니다.
    /// </summary>
    public Result Complete()
    {
        AssistantSpan CompleteSpan = new() 
        {
            //
            AssistantBlocks = AssistantBlocks.ToList(),
            InputTokens = InputTokens,
        };
        
        // 도구 실행 요청이 있는지 체크
        List<Block.ToolUse> ToolCalls = AssistantBlocks.OfType<Block.ToolUse>().ToList();
        
        // 도구 사용 
        if (ToolCalls.Count > 0 && FinalStopReason is StopReason.ToolUse)
            return new Result.ExecuteTools(CompleteSpan, ToolCalls);

        // 서버에 문제가 있었으므로 다시 실행
        if (FinalStopReason is StopReason.PauseTurn)
            return new Result.Continue(CompleteSpan);
        
        return new Result.EndSpan(CompleteSpan);
    }
}