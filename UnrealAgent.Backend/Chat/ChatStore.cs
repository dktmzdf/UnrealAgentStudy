using UnrealAgent.Backend.Core;

namespace UnrealAgent.Backend.Chat;

/// <summary>
/// UI에 표시할 채팅 메시지 저장소입니다.
/// ChatEvent를 처리하여 ChatUIMessage 목록을 구성합니다.
/// </summary>
public sealed class ChatStore 
{
    /// <summary>UI에 표시되는 채팅 메시지 목록입니다.</summary>
    public List<ChatUIMessage> Messages { get; } = [];
    
    /// <summary>현재 턴에서 응답 수신이 시작되었는지 여부입니다.</summary>
    /// 현재 답을 하고있나?를 보여주는것 UI에서 사용
    public bool bIsReceiving { get; private set; }
    
   
    /// <summary>
    /// ChatEvent를 처리하여 UI 메시지를 업데이트합니다.
    /// </summary>
    /// AgentRunner에서 메세지 완료 처리가 끝난후 실행됨
    public void Process(ChatEvent Evt)
    {
        //사용자가 보넀을때 true로 바뀌게
        bIsReceiving = Evt is ChatEvent.User;
        
        switch (Evt)
        {
            case ChatEvent.User { Content: var Content, ImageMediaType: var MediaType, ImageBase64: var Base64 }:
            {
                Messages.Add(new ChatUIMessage.User(Content, MediaType, Base64));

                break;
            }

            case ChatEvent.Assistant { Content: var Content }:
            {
                ThinkingComplete();
                
                //^1는 가장 뒤를 가르키는 방법임
                //^는 끝에서부터 인덱스(index from end)
                if (Messages.Count > 0 && Messages[^1] is ChatUIMessage.Assistant)
                {
                    //나중에 온 메세지를 처음에 있던 메세지에 추가해서 저장함
                    //스트리밍 방식이라 이런 방식을 취함 
                    Messages[^1] = Messages[^1].Append(Content);
                }
                else
                {
                    Messages.Add(new ChatUIMessage.Assistant(Content));
                }
                
                break;
            }
                
            case ChatEvent.Thinking { Content: var Content }:
            {
                //스트리밍이라서 위랑 마찬가지
                if (Messages.Count > 0 && Messages[^1] is ChatUIMessage.Thinking { bIsCompleted: false })
                {
                    Messages[^1] = Messages[^1].Append(Content);
                }
                else
                {
                    Messages.Add(new ChatUIMessage.Thinking(Content)
                    {
                        StartTime = DateTime.Now,
                        bIsCompleted = false
                    });
                }

                break;
            }

            //도구 시작 
            //INput은 어떤 요청인지의 변수
            case ChatEvent.ToolStart { ToolUseId: var ToolUseId, Name: var Name, Input: var Input }:
            {
                ThinkingComplete();

                //시작했을땐 결과가 없을테니 빈 문자열 보냄
                Messages.Add(new ChatUIMessage.Tool(Name, "")
                {
                    ToolUseId = ToolUseId,
                    Input = Input,
                    StartTime = DateTime.Now,
                    bIsCompleted = false
                });
                
                break;
            }

            //도구 끝
            //위랑 다른건 결과
            case ChatEvent.ToolEnd { ToolUseId: var EndToolUseId, Name: var Name, Result: var Result }:
            {
                (int ToolIdx, ChatUIMessage.Tool? ToolMsg) = FindPendingTool(EndToolUseId, Name);

                //도구 없다...!
                if (ToolIdx < 0)
                    return;

                Messages[ToolIdx] = ToolMsg! with
                {
                    Content = Result,
                    ElapsedSeconds = (DateTime.Now - ToolMsg.StartTime).TotalSeconds,
                    bIsCompleted = true
                };

                break;
            }
            
            case ChatEvent.System { Content: var Content }:
            {
                Messages.Add(new ChatUIMessage.System(Content));
                break;
            }
            
            case ChatEvent.Command { Name: var Name, Argument: var Argument }:
            {
                if (Name.Equals("Clear", StringComparison.OrdinalIgnoreCase))
                {
                    Messages.Clear();
                }
                
                break;
            }
            
            case ChatEvent.Done:
            {
                ThinkingComplete();
                
                break;
            }
        }
    }

    /// <summary>미완료 Thinking 메시지를 완료 처리합니다.</summary>
    /// Thinking은 끝난다라는걸 따로 해줘야됨
    private void ThinkingComplete()
    {
        if (Messages.Count > 0 && Messages[^1] is ChatUIMessage.Thinking { bIsCompleted: false } T)
        {
            Messages[^1] = T with
            {
                ElapsedSeconds = (DateTime.Now - T.StartTime).TotalSeconds,
                bIsCompleted = true
            };
        }
    }
    
    /// <summary>tool_use ID가 일치하는 pending Tool 메시지의 인덱스와 객체를 찾습니다.</summary>
    /// 도구를 여러개 실행할수 있는데 문제는 도구 실행시간이 죄다 다르기 때문에 도구가 순서대로 끝나지 않을거임
    /// 따라서 우리는 클로드가 주는 도구의 고유한 ID를 가지고 구분하고 찾기 위해 이 함수를 만듬
    /// 물런 Id가 없으면 이름으로 찾겠지만 거의 없을거임
    private (int Index, ChatUIMessage.Tool? Tool) FindPendingTool(string ToolUseId, string Name)
    {
        for (int I = Messages.Count - 1; I >= 0; I--)
        {
            if (Messages[I] is ChatUIMessage.Tool { bIsCompleted: false } T &&
                (string.IsNullOrWhiteSpace(ToolUseId) ? T.Name == Name : T.ToolUseId == ToolUseId))
                return (I, T);
        }

        return (-1, null);
    }
}