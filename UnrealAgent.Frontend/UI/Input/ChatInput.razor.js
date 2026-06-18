/**
 * textarea에 Enter→전송 키 바인딩을 설정합니다.
 * Shift+Enter는 줄바꿈을 유지합니다.
 */
///키보드 처리는 razor로 할수 없더라...
//자바스크립트는 전이랑 지금이랑 똑같으며는 새로 빌드하는건 비효율적이라 캐시를 사용하는데
//문제는 지금같이 함수의 내용만 바뀌는 경우엔 나머지 함수 추가나 이름이 안바뀌었으므로 캐시 그대로 사용됨 따라서 변경이 안되는 경우가 생김
//그래서 트릭을 써서 캐시를 지우고 다시 쓰자
export function setupKeyBindings(textarea)
{
    textarea.addEventListener("keydown", function (e)
    {
        if (e.key === "Enter" && !e.shiftKey)
        {
            e.preventDefault();
            textarea.closest("form").requestSubmit();
        }
        else if (e.key === "Tab" && e.shiftKey)
        {
            e.preventDefault();
            dotNetRef.invokeMethodAsync("CycleMode");
        }
    });
}