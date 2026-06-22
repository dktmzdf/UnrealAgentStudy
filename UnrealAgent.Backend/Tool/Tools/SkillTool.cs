using System.ComponentModel;
using System.Text.Json.Serialization;
using UnrealAgent.Backend.Agent;
using UnrealAgent.Backend.Skill;
using UnrealAgent.Backend.Tool.Attributes;

namespace UnrealAgent.Backend.Tool.Tools;

/// <summary>
/// 스킬을 실행하는 메타 도구입니다.
/// 모델이 대화 맥락에서 적절한 스킬을 판단하여 호출합니다.
/// 스킬 본문을 도구 결과로 반환하면, 모델이 해당 지침을 따릅니다.
/// </summary>
/// 스킬md를 실제로 실행하는 도구. LLM이 판단하에 스킬을 사용하겠다고 걸정했으면 이 함수가 실행됨
/// 그런데 생각해보면 이게 LLM에서 직접 만들어서 쓰는게 아니라 이미 있는걸 쓰기 때문에 프로그램이나 배치파일이 이미 있고 어떻게 실행하는지 설명서 까지 있어야됨
/// git같은거에 쓰면 좋다
[AgentTool("skill", """
                    Execute a skill within the main conversation.

                    When users ask you to perform tasks, check if any of the available skills match.
                    Skills provide specialized capabilities and domain knowledge.

                    How to invoke:
                    - Use this tool with the skill name and optional arguments
                    - Examples:
                      - skill: "build" - invoke the build skill

                    Important:
                    - When a skill matches the user's request, this is a BLOCKING REQUIREMENT:
                      invoke the relevant skill BEFORE generating any other response about the task
                    - NEVER mention a skill without actually calling this tool
                    - Do not invoke a skill that is already running
                    - Follow the returned instructions exactly
                    """)]
/*
 메인 대화에서 기술을 실행합니다.

   사용자가 작업을 수행하도록 요청할 때, 사용 가능한 기술 중 어느 것이 일치하는지 확인하세요.
   기술은 전문적인 역량과 도메인 지식을 제공합니다.

   호출 방법:
   - 이 도구를 스킬 이름과 선택적 인수와 함께 사용하세요
   - 예시:
     - 스킬: "빌드" - 빌드 스킬 호출

   중요:
   - 기술이 사용자의 요청과 일치할 때, 이것은 차단 요구 사항입니다:
     작업에 대한 다른 응답을 생성하기 전에 관련 기술을 호출합니다
   - 이 도구를 실제로 호출하지 않고는 기술을 언급하지 마세요
   - 이미 실행 중인 기술을 호출하지 마십시오
   - 반환된 지침을 정확히 따르세요
 */
public class SkillTool(SkillRegistry SkillRegistry) : AgentTool<SkillTool.Input>
{
    /// <summary>skill 도구의 입력 파라미터입니다.</summary>
    /// 스킬이름만 넘기면 알아서 실행하게
    public sealed record Input(
        [property: JsonPropertyName("skill")]
        [property: Description("The skill name")]
        string Skill);

    /// <summary>
    /// 스킬을 찾아 본문을 시스템 지시로 반환합니다.
    /// </summary>
    protected override Task<ToolResult> ExecuteAsync(Input Args, AgentSession Session, CancellationToken Ct)
    {
        SkillDefinition? Skill = SkillRegistry.GetSkill(Args.Skill);

        if (Skill is null)
            return Task.FromResult(ToolResult.Error($"Unknown skill: '{Args.Skill}'."));

        // 모델 자동 호출 차단 체크
        if (Skill.bDisableModelInvocation)
            return Task.FromResult(ToolResult.Error(
                $"Skill '{Args.Skill}' cannot be invoked by the model. User must invoke it manually with /{Args.Skill}."));

        return Task.FromResult(ToolResult.Success(Skill.BuildInstruction()));
    }
}