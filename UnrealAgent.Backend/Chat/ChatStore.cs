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
            case ChatEvent.User { Content: var Content }:
            {
                Messages.Add(new ChatUIMessage.User(Content));
                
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

            case ChatEvent.System { Content: var Content }:
            {
                Messages.Add(new ChatUIMessage.System(Content));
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
}