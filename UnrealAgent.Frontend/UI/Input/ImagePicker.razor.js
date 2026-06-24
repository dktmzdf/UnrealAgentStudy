/**
 * 숨겨진 file input을 클릭하여 파일 다이얼로그를 엽니다.
 * 선택된 이미지를 Base64로 변환하여 C#에 전달합니다.
 */
//이미지를 선택하고 바이너리로 읽어들이려면 자바스크립트가 필요함
// 초기화 시 1회만 호출 (핸들러 등록)
//MacOS버전
export function attach(ButtonRef, FileInputRef, dotNetRef)
{
    // 파일 선택 시 호출되도록 등록
    FileInputRef.onchange = function ()
    {
        var file = FileInputRef.files[0];
        if (!file)
            return;

        var reader = new FileReader();
        reader.onload = function ()
        {
            var base64 = reader.result.split(",")[1];
            var mimeType = file.type || "image/png";
            dotNetRef.invokeMethodAsync("OnImagePicked", mimeType, base64);
        };
        reader.readAsDataURL(file);

        FileInputRef.value = "";
    };

    // 사용자 클릭 → 같은 동기 스택 안에서 click() 호출 (Safari 핵심)
    ButtonRef.onclick = function ()
    {
        FileInputRef.click();
    };
}
//윈도우 버전
export function pick(FileInputRef, dotNetRef)
{
    // 파일 선택시 호출되도록 함수 등록
    FileInputRef.onchange = function ()
    {
        var file = FileInputRef.files[0];
        if (!file)
            return;

        // 읽으면 호출되도록 함수 등록
        var reader = new FileReader();
        reader.onload = function ()
        {
            var base64 = reader.result.split(",")[1];
            var mimeType = file.type || "image/png";
            dotNetRef.invokeMethodAsync("OnImagePicked", mimeType, base64);
        };

        // 파일 읽기 시작
        reader.readAsDataURL(file);

        FileInputRef.value = "";
    };

    // 파일 다이얼로그 활성화
    FileInputRef.click();
}