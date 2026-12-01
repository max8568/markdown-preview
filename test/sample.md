# MdPreview 測試文件

[跳到流程圖](#流程圖) ・ [外部連結](https://example.com)

## 表格

| 項目 | 狀態 | 備註 |
|------|:----:|------|
| 表格 | ✅ | 置中對齊 |
| 程式碼 | ✅ | 語法上色 |
| Mermaid | ✅ | 流程圖 |

## 程式碼

```csharp
public static int Add(int a, int b)
{
    return a + b; // 加法
}
```

```python
def greet(name: str) -> str:
    return f"Hello, {name}"
```

行內 `code` 也要有底色。

## 流程圖

```mermaid
flowchart LR
    A[雙擊 .md] --> B{有存過嗎?}
    B -- 是 --> C[顯示預覽]
    B -- 否 --> D[編輯]
    D --> C
```

## 錯誤的 Mermaid

```mermaid
flowchart LR
    A --> 
```

> 引言區塊
>
> - 清單一
> - 清單二

1. 第一
2. 第二
   - 子項目
