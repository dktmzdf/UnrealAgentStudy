using Microsoft.AspNetCore.Components;
using UnrealAgent.Backend.Agent;
using UnrealAgent.Backend.Security;
using UnrealAgent.Backend.Core;

namespace UnrealAgent.Frontend.Page;

public partial class Chat : IAsyncDisposable
{
    /// <summary>에이전트 실행 서비스입니다.</summary>
    [Inject] private AgentRunner AgentRunner { get; set; } = null!;

    /// <summary>에이전트 세션입니다.</summary>
    [Inject] private AgentSession AgentSession { get; set; } = null!;

    /// <summary>설정 패널 표시 여부입니다.</summary>
    private bool bShowSettings;

    /// <summary>설정 패널을 토글합니다.</summary>
    private void ToggleSettings() => bShowSettings = !bShowSettings;

    /// <summary>플랜 사용량 패널 표시 여부입니다.</summary>
    private bool bShowUsage;

    /// <summary>플랜 사용량 패널을 토글합니다.</summary>
    private void ToggleUsage() => bShowUsage = !bShowUsage;

    /// <summary>현재 대기 중인 권한 요청입니다.</summary>
    private ChatEvent.ToolPermissionRequest? PendingPermission;
    
    /// <summary>선택된 팀원 포트입니다. null이면 리더 탭입니다.</summary>
    private int? SelectedTeammatePort;


    //UI로딩이 완료된 이후 바로 호출되는 함수 언리얼 BeginPlay와 같음
    protected override void OnInitialized()
    {
        //컴퓨터마다 등록되는게 달라서 +=로 하면 두번 등록될수있음
        AgentRunner.OnChatEvent = OnChatEvent;
    }

    public async ValueTask DisposeAsync()
    {
        if(AgentRunner.OnChatEvent == OnChatEvent)
            AgentRunner.OnChatEvent = null;
        await ValueTask.CompletedTask;
    }
    
    /// <summary>
    /// AgentRunner의 ChatEvent를 UI 스레드에서 처리합니다.
    /// Store 수정과 렌더링이 같은 스레드에서 실행되어 스레드 안전성을 보장합니다.
    /// </summary>
    /// InvokeAsync는 렌더링 스레드에서 실행됨
    private Task OnChatEvent(ChatEvent Evt) => InvokeAsync(() =>
    {
        //왜 이걸안하면 UI를 안띄워주는거지?....
        if (Evt is ChatEvent.ToolPermissionRequest Req)
            PendingPermission = Req;
        else
            AgentRunner.Store.Process(Evt);
        
        // 변경된 상태를 Blazor에 렌더링 요청
        StateHasChanged();
    });
    
    /// <summary>권한 다이얼로그에서 사용자가 결정했을 때 호출됩니다.</summary>
    /// 권한 다이얼로그는 사용자가 선택하면 사라져야해서 따로 구현해됨
    private void HandlePermissionDecision(ToolPermission Decision)
    {
        //이함수에 값이 설정되면서 AgentLoop의 대기상태가 풀림
        PendingPermission?.Tcs.TrySetResult(Decision);
        PendingPermission = null;
    }
}