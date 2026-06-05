using System.ComponentModel;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using Anthropic.Models.Messages;
using UnrealAgent.Backend.Agent;
using UnrealAgent.Backend.Auth;
using UnrealAgent.Backend.Tool.Attributes;

namespace UnrealAgent.Backend.Tool.Tools;

/// <summary>
/// 웹 검색 도구입니다. 키워드 기반으로 여러 검색 결과(제목, URL, 게시일)를 반환합니다.
/// 특정 페이지의 본문을 읽지는 않습니다.
/// </summary>
[AgentTool("web_search", """
                         Allows the assistant to search the web and use the results to inform responses.
                         - Provides up-to-date information for current events and recent data.
                         - Use this tool for accessing information beyond your knowledge cutoff.
                         - Searches are performed automatically within a single API call.
                         - Domain filtering is supported to include or block specific websites.

                         IMPORTANT - Use the correct year in search queries:
                           - You MUST use the current year when searching for recent information,
                             documentation, or current events.
                           - Example: If the user asks for "latest React docs", search for
                             "React documentation" with the current year, NOT last year.
                         """)]
/*
 * Allows the assistant to search the web and use the results to inform responses.
   
   어시스턴트가 웹을 검색하고 그 결과를 활용해 응답을 작성할 수 있게 합니다.
   현재 이벤트 및 최근 데이터에 대한 최신 정보를 제공합니다.
   지식 컷오프 이후의 정보에 접근할 때 이 도구를 사용하세요.
   검색은 단일 API 호출 내에서 자동으로 수행됩니다.
   특정 웹사이트를 포함하거나 차단하는 도메인 필터링이 지원됩니다.
   
   중요 - 검색 쿼리에 올바른 연도를 사용하세요:
   
   최근 정보, 문서, 또는 시사 정보를 검색할 때는 반드시 현재 연도를
   사용해야 합니다.
   예시: 사용자가 "최신 React 문서"를 요청하면, 작년이 아니라
   현재 연도를 붙여 "React documentation"으로 검색하세요.
 */
public class WebSearch(AuthConfig Auth) : AgentTool<WebSearch.Input>
{
  /// <summary>web_search 도구의 입력 파라미터입니다.</summary>
  /// Query : 웹에 검색할때 쓰는 문장 아니면 단어
  /// AllowedDomains : 이 웹사이트들에서만 검색 가능하게 함
  /// BlockedDomains : 이 웹사이트에선 검색하면 안됨
  public sealed record Input(
    [property: JsonPropertyName("query")]
    [property: Description("The search query to use")]
    string Query,
    [property: JsonPropertyName("allowed_domains")]
    [property: Description("Only include search results from these domains")]
    string[]? AllowedDomains = null,
    [property: JsonPropertyName("blocked_domains")]
    [property: Description("Never include search results from these domains")]
    string[]? BlockedDomains = null);
  
  /// <summary>서브 API 호출당 최대 검색 횟수입니다.</summary>
  private const int MaxUses = 30;
  
  /// <summary>
  /// 서브 API 호출로 웹 검색을 실행하고 결과를 반환합니다.
  /// </summary>
  protected override async Task<ToolResult> ExecuteAsync(Input Args, AgentSession Session, CancellationToken Ct)
  {
    if (Auth.Client is null)
      return ToolResult.Error("인증이 설정되지 않았습니다.");
        
    string CurrentMonth = DateTime.Now.ToString("MMMM yyyy", CultureInfo.InvariantCulture);
        
    //WebSearchTool20250305는 클로드 API 근데 이름 네이밍 진짜 깨네
    WebSearchTool20250305 SearchTool = new()
    {
      AllowedDomains = Args.AllowedDomains?.ToList(),
      BlockedDomains = Args.BlockedDomains?.ToList(),
      MaxUses = MaxUses
    };
        
    // 서브 API 호출로 검색을 실행합니다.
    //이건 CreateStream를 써봐야 유저가 보는게 아니기때문에 그냥 Create를 써서 결과를 한번에 보여주는게 훨씬 좋음
    Message Response = await Auth.Client.Messages.Create(new MessageCreateParams
    {
      Model = "claude-haiku-4-5-20251001",
      MaxTokens = 1024,
      System = new List<TextBlockParam>
      {
        new()
        {
          Text =
            $"You are an assistant for performing a web search tool use. The current month is {CurrentMonth}."
        }
      },
      Messages = new List<MessageParam>
      {
        new()
        {
          Role = Role.User,
          Content = $"Perform a web search for the query: {Args.Query}"
        }
      },
      Tools = new List<ToolUnion> { SearchTool }
    }, Ct);
        
    // 응답에서 검색 결과를 추출합니다.
    return ToolResult.Success(ExtractSearchResults(Response));
  }
  
  /// <summary>
  /// API 응답에서 검색 결과를 추출하여 JSON 배열로 반환합니다.
  /// </summary>
  /// 웹서치 결과물 파싱
  private static string ExtractSearchResults(Message Response)
  {
    List<SearchResultEntry> Entries = [];

    //그냥 요대로 쓸것 클로드가 이렇게 만듬
    foreach (ContentBlock Block in Response.Content)
    {
      if (Block.TryPickWebSearchToolResult(out WebSearchToolResultBlock? SearchResult))
      {
        if (SearchResult.Content.TryPickWebSearchResultBlocks(out IReadOnlyList<WebSearchResultBlock>? Results))
        {
          foreach (WebSearchResultBlock Result in Results)
            Entries.Add(new SearchResultEntry(Result.Title, Result.Url, Result.PageAge));
        }
        //웹검색 실패
        else if (SearchResult.Content.TryPickError(out WebSearchToolResultError? Error))
        {
          Entries.Add(new SearchResultEntry($"Search error: {Error.ErrorCode.Raw()}", "", null));
        }
      }
    }
        
    return Entries.Count == 0 ? "No search results found." : JsonSerializer.Serialize(Entries);
  }
    
  /// <summary>검색 결과 항목입니다.</summary>
  /// 웹 서치 결과 파싱 형식
  private sealed record SearchResultEntry(
    [property: JsonPropertyName("title")] string Title,
    [property: JsonPropertyName("url")] string Url,
    [property: JsonPropertyName("page_age")] string? PageAge);
}