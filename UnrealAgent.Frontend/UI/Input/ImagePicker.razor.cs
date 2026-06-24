using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;
using UnrealAgent.Frontend.Infrastructure;

namespace UnrealAgent.Frontend.UI.Input;

public partial class ImagePicker : JsComponentBase
{
    /// <summary>이미지 변경 시 부모에 알리는 콜백입니다.</summary>
    [Parameter] public EventCallback OnChanged { get; set; }

    /// <summary>현재 첨부된 이미지의 MIME 타입입니다.</summary>
    public string? ImageMediaType { get; private set; }

    /// <summary>현재 첨부된 이미지의 Base64 데이터입니다.</summary>
    public string? ImageBase64 { get; private set; }

    //MacOS에서 동작할수있게 버튼 참조를 따로 만듬
    private ElementReference ButtonRef;
    
    /// <summary>파일 다이얼로그 참조입니다.</summary>
    private ElementReference FileInputRef;

    /// <summary>.NET에서 JS가 호출할 수 있는 참조입니다.</summary>
    private DotNetObjectReference<ImagePicker>? DotNetRef;

    
    //MacOS버전 왜 이렇게 바뀌었는지는 파일 맨아래를 확인
    protected override async Task OnModuleLoaded()
    {
        DotNetRef = DotNetObjectReference.Create(this);

        // 버튼과 file input을 연결 (onchange 등록 + 클릭 핸들러 설정)
        await Module.InvokeVoidAsync("attach", ButtonRef, FileInputRef, DotNetRef);
    }
    //윈도우 버전
    // protected override Task OnModuleLoaded()
    // {
    //     DotNetRef = DotNetObjectReference.Create(this);
    //     return Task.CompletedTask;
    // }
    //
    // /// <summary>파일 다이얼로그를 엽니다.</summary>
    // private async Task Pick()
    // {
    //     //자바스크립트 호출
    //     await Module.InvokeVoidAsync("pick", FileInputRef, DotNetRef);
    // }

    /// <summary>JS에서 이미지 선택 완료 시 호출됩니다.</summary>
    [JSInvokable]
    public async Task OnImagePicked(string MediaType, string Base64)
    {
        ImageMediaType = MediaType;
        ImageBase64 = Base64;

        await OnChanged.InvokeAsync();
    }

    /// <summary>첨부된 이미지를 제거합니다.</summary>
    public async Task Clear()
    {
        ImageMediaType = null;
        ImageBase64 = null;
        
        await OnChanged.InvokeAsync();
    }
}

/*
 MacOS에서 문제와 해결
 ## 문제
   
   Safari(WKWebView)에서 `<input type="file">`의 파일 다이얼로그가 열리지 않음. 에러도 없이 조용히 실패.
   
   **원인:** Safari는 `input.click()`을 **사용자 클릭과 동일한 동기 콜스택 안에서 호출할 때만** 허용한다. 기존 코드는 버튼 클릭 → C# `Pick()` → `await Module.InvokeVoidAsync("pick", ...)` 경로를 탔는데, 이 `await` 마샬링 시점에 사용자 제스처 컨텍스트가 끊긴다. 그 뒤 도달한 `click()`은 Safari가 "프로그램이 임의로 부른 호출"로 간주해 무시한다. (Windows의 WebView2는 이 정책이 느슨해 우연히 동작했음.)
   
   ## 해결
   
   `click()` 호출을 C# interop 경로에서 제거하고, **버튼 클릭 → `click()`을 JS 내부 동기 스택 안에서 처리**하도록 변경.
   
   - C#은 모듈 로드 시 `attach`를 1회 호출해 **연결만** 수행 (`onchange` 핸들러 등록 + 버튼 `onclick` 설정).
   - 버튼에는 Blazor `@onclick`을 걸지 않음. (걸면 다시 C#→JS await 경로를 타서 동일하게 실패.) 버튼 클릭은 JS의 `ButtonRef.onclick`이 직접 받아 그 자리에서 `FileInputRef.click()` 호출.
   - C#은 파일 선택 *후* `OnImagePicked` 콜백으로 결과(mimeType, base64)만 수신.
   
   ## 핵심 원칙
   
   `input.click()`은 반드시 사용자 클릭과 같은 동기 콜스택 안에서 호출되어야 한다. Blazor의 `await` interop을 거치면 이 조건이 깨지므로, 클릭 트리거 경로 전체를 JS로 옮긴다.
   
   ## 부가 주의사항
   
   `<input>`을 `display:none`으로 숨기면 일부 Safari 버전에서 `click()`이 막힐 수 있다. 숨길 경우 `position:absolute; opacity:0; width:1px; height:1px; pointer-events:none;`로 화면 밖에 두되 DOM에는 살려둔다.
   
   ---
   
   문서에 그대로 붙일 수 있게 정리했습니다. 마크다운 파일로 만들어 드릴까요, 아니면 이 형태로 충분한가요?
 */