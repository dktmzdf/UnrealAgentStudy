using UnrealAgent.Backend.Chat;
using UnrealAgent.Backend.Conversation;
using UnrealAgent.Backend.Core;

namespace UnrealAgent.Backend.Agent.Middleware;

/// <summary>
/// 미들웨어 체인을 조립하여 실행하는 에이전트 파이프라인입니다.
/// 미들웨어는 Use() 호출 순서대로 실행됩니다.
/// </summary>
public sealed class AgentPipeline
{
    //연결되어있는 미들웨어
    private readonly List<IAgentMiddleware> Middlewares = [];
    //시작점
    private AgentDelegate? Pipeline;
    
    /// <summary>미들웨어를 파이프라인에 추가합니다.</summary>
    /// A-B-C 순서의 파이프 라인이라고 했을때 A-B를 맡음
    public AgentPipeline Use(IAgentMiddleware Middleware)
    {
        Middlewares.Add(Middleware);
        return this;
    }
    
    /// <summary>파이프라인의 최종 단계(에이전트 루프)를 설정하고 빌드합니다.</summary>
    /// A-B-C 순서의 파이프 라인이라고 했을때 마지막 C를 맡음
    /// 이 함수는 위의 Use로 넣어준 미들웨어를 연결시켜주고 인자로 받은 Terminal를 마지막에 연결시켜 파이프라인을 만듬
    public AgentPipeline Run(AgentDelegate Terminal)
    {
        AgentDelegate Current = Terminal;

        // 역순으로 체이닝합니다. 마지막 미들웨어의 Next가 Terminal을 가리킵니다.
        for (int I = Middlewares.Count - 1; I >= 0; I--)
        {
            Middlewares[I].SetNext(Current);
            Current = Middlewares[I].InvokeAsync;
        }

        Pipeline = Current;
        return this;
    }
    
    /// <summary>파이프라인을 실행합니다.</summary>
    public IAsyncEnumerable<ChatEvent> RunAsync(UserInput Input, AgentSession Session, CancellationToken Ct)
        => (Pipeline ?? throw new InvalidOperationException("Run()으로 파이프라인을 빌드해야 합니다."))
            (Input, Session, Ct);
}