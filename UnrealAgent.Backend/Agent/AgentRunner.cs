using Microsoft.Extensions.Hosting;
using UnrealAgent.Backend.Chat;
using UnrealAgent.Backend.Conversation;
using UnrealAgent.Backend.Core;

namespace UnrealAgent.Backend.Agent;

/// <summary>
/// 메시지 큐 + 에이전트 호출 + ChatStore 관리를 담당하는 서비스입니다.
/// 리더와 팀원 모두 동일한 서비스를 사용합니다.
/// Store 수정은 직접 하지 않고 OnChatEvent를 통해 UI 스레드에서 실행합니다.
/// </summary>
/// 백그라운드에서 돌리기 위해 BackgroundService 상속
public sealed class AgentRunner(AgentSession Session) : BackgroundService
{
    /// <summary>반응형 상태 관리자입니다.</summary>
    public ChatStore Store { get; } = new();
    
    /// <summary>사용자 입력을 순서대로 보관하는 메시지 큐입니다.</summary>
    private readonly Queue<UserInput> MessageQueue = new();

    /// <summary>큐에 메시지가 도착하면 BackgroundService 루프를 깨우는 시그널입니다.</summary>
    /// 벨
    /// 가벼운 세마포어
    private readonly SemaphoreSlim Signal = new(0);
    
    /// <summary>ChatEvent 발생 시 UI 스레드에서 처리할 이벤트입니다.</summary>
    /// UI 연결 이벤트 UI 로딩 후 Chat.razor의 OnInitialized 함수에서 후킹됨
    /// Unreal에선 이벤트가 두번 등록될수있으므로 event키워드를 뺌
    public Func<ChatEvent, Task>? OnChatEvent;

    
    protected override async Task ExecuteAsync(CancellationToken Ct)
    {
        while (!Ct.IsCancellationRequested)
        {
            // 시그널 대기 — EnqueueMessage 메시지 도착 시 해제
            //어디선가 시그널을 울릴때까지 무한정 대기
            await Signal.WaitAsync(Ct);
            
            // 메시지 큐를 순차 처리합니다.
            await DrainQueue();
        }
    }
    
    /// <summary>
    /// 메시지를 큐에 추가하고 BackgroundService 루프를 깨웁니다.
    /// </summary>
    public async Task EnqueueMessage(UserInput Input)
    {
        // 사용자 메세지 UI를 위해 추가
        //아무리 생각해도 UI 리프레쉬를 위해 여기가 코드 박는건 아닌것 같은데
        await DispatchEventAsync(new ChatEvent.User(Input.Text, Input.ImageMediaType, Input.ImageBase64));
        
        MessageQueue.Enqueue(Input);
        //시그널을 깨운다
        Signal.Release();
    }
    
    /// <summary>
    /// 큐에서 메시지를 하나씩 꺼내 순차적으로 처리합니다.
    /// </summary>
    private async Task DrainQueue()
    {
        //요청을 하나 꺼낸다
        while (MessageQueue.TryDequeue(out UserInput? Input))
        {
            try
            {
                //처리한다
                await foreach (ChatEvent Evt in Session.ProcessMessage(Input))
                {
                    //야호! 다되었다 UI로 보내자
                    await DispatchEventAsync(Evt);
                }
            }
            catch (Exception e)
            {
                await DispatchEventAsync(new ChatEvent.System(e.Message));
            }
        }
    }
    
    /// <summary>
    /// ChatEvent를 UI 스레드로 디스패치합니다.
    /// </summary>
    private Task DispatchEventAsync(ChatEvent Evt)
    {
        if (OnChatEvent is { } Handler)
            return Handler(Evt);

        // 구독자가 없으면 (UI 미로드 상태) 직접 Store에 누적
        //UI 미로딩이면 일단 저장해놓음 근데 UI 미로딩상태면 일단 끝내야하는거 아닌가...?
        Store.Process(Evt);
        return Task.CompletedTask;
    }
}