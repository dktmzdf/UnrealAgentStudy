using Anthropic.Models.Messages;
using Block = UnrealAgent.Backend.Core.Block;

namespace UnrealAgent.Backend.Conversation;

/// <summary>
/// Claude API 대화 히스토리를 관리합니다.
/// MessageSpan 기반으로 사용자 턴과 API 호출 결과를 구조화하여 저장합니다.
/// </summary>
/// MessageSpan를 관리하는 함수
public class Conversation
{
    /// <summary>메시지 구간(사용자 1턴) 목록입니다.</summary>
    private readonly List<MessageSpan> MessageSpans = [];
    
    /// <summary>MessageSpan을 추가하고 반환합니다.</summary>
    /// 대화의 시작은 유저가 입력한걸 보내는것 부터 시작함으로 MessageSpan의 생성은 유저 Input이 가장 먼저 옴
    public MessageSpan AddMessageSpan(string Input)
    {
        MessageSpan MessageSpan = new() { UserInput = Input };
        MessageSpans.Add(MessageSpan);
        
        return MessageSpan;
    }
    
    /// <summary>
    /// 도메인 모델을 Anthropic API 메시지 형식으로 변환합니다.
    /// API는 user ↔ assistant 교대를 요구하며, tool_result는 user role로 전송합니다.
    /// 예: [user] → [assistant: text+tool_use] → [user: tool_result] → [assistant: text] …
    /// </summary>
    /// 지금까지의 도메인 모델(MessageSpan 같은 것)을 Anthropic API가 원하는 방식으로 변환해주는 함수
    public List<MessageParam> ToAnthropicMessages()
    {
        List<MessageParam> Messages = [];

        foreach (MessageSpan MessageSpan in MessageSpans)
        {
            // user 메시지입니다. 
            if (MessageSpan.UserInput is not null)
                Messages.Add(ConvertUserInput(MessageSpan.UserInput));

            // Assistant 메세지 입니다.
            foreach (AssistantSpan Span in MessageSpan.AssistantSpans)
            {
                Messages.Add(ConvertAssistantBlocks(Span.AssistantBlocks));
            }
        }
        
        return Messages;
    }
    /// <summary>
    /// UserInput을 Anthropic API 메시지로 변환합니다.
    /// 이미지가 없으면 텍스트 전용, 있으면 이미지 + 텍스트 블록으로 구성합니다.
    /// </summary>
    private static MessageParam ConvertUserInput(UserInput Input)
    {
        List<ContentBlockParam> Blocks = new List<ContentBlockParam>();
        
        if (!string.IsNullOrWhiteSpace(Input.Text))
            Blocks.Add(new TextBlockParam { Text = Input.Text });
        
        return new MessageParam { Role = Role.User, Content = Blocks };
    }

    /// <summary>
    /// 도메인 Block 목록을 Anthropic API 어시스턴트 메시지로 변환합니다.
    /// </summary>
    private static MessageParam ConvertAssistantBlocks(IReadOnlyList<Block> Blocks)
    {
        List<ContentBlockParam> ContentBlocks = new List<ContentBlockParam>();

        foreach (Block Block in Blocks)
        {
            switch (Block)
            {
                case Block.Text { Content: { } Content }:
                {
                    ContentBlocks.Add(new TextBlockParam { Text = Content });
                    break;
                }

                //Signature가 없으면 API쪽에서 거부때림
                case Block.Thinking { Content: { } Content, Signature: { } Signature }:
                {
                    ContentBlocks.Add(new ThinkingBlockParam { Thinking = Content, Signature = Signature });
                    break;
                }
            }
        }
        
        return new MessageParam { Role = Role.Assistant, Content = ContentBlocks };
    }
}