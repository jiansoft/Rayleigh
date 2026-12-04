using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;

namespace jIAnSoft.Rayleigh;

// ================================
// Ok<T> / Err<E> - 包裹記錄
// ================================

/// <summary>
/// 代表成功的包裹記錄，可隱式轉換為 <see cref="Result{T,E}"/>。
/// </summary>
/// <typeparam name="T">成功值的類型。</typeparam>
/// <param name="Value">成功的值。</param>
/// <remarks>
/// <para>
/// 此 record 提供更直覺的語法來建立成功結果，支援隱式轉換至任意錯誤類型的 <see cref="Result{T,E}"/>。
/// </para>
/// </remarks>
/// <example>
/// <code>
/// // 使用 Ok wrapper（適用於需要明確表達意圖的場景）
/// Result&lt;int, string&gt; Divide(int a, int b)
/// {
///     if (b == 0) return new Err&lt;string&gt;("Division by zero");
///     return new Ok&lt;int&gt;(a / b);
/// }
///
/// // 或直接使用隱式轉換（推薦寫法）
/// Result&lt;int, string&gt; Divide2(int a, int b)
/// {
///     if (b == 0) return "Division by zero";
///     return a / b;
/// }
/// </code>
/// </example>
public readonly record struct Ok<T>(T Value)
{
    /// <inheritdoc/>
    public override string ToString() => $"Ok({Value})";
}

/// <summary>
/// 代表失敗的包裹記錄，可隱式轉換為 <see cref="Result{T,E}"/>。
/// </summary>
/// <typeparam name="TE">錯誤類型。</typeparam>
/// <param name="Error">錯誤資訊。</param>
/// <remarks>
/// <para>
/// 此 record 提供更直覺的語法來建立錯誤結果，支援隱式轉換至任意成功類型的 <see cref="Result{T,E}"/>。
/// </para>
/// </remarks>
/// <example>
/// <code>
/// // 使用 Err wrapper
/// Result&lt;User, ValidationError&gt; ValidateUser(UserDto dto)
/// {
///     if (string.IsNullOrEmpty(dto.Name))
///         return new Err&lt;ValidationError&gt;(ValidationError.NameRequired);
///     return new Ok&lt;User&gt;(new User(dto.Name));
/// }
/// </code>
/// </example>
public readonly record struct Err<TE>(TE Error)
{
    /// <inheritdoc/>
    public override string ToString() => $"Err({Error})";
}


// ================================
// Result<T, E> - 高性能零分配版
// ================================

/// <summary>
/// 表示 <see cref="Result{T,TE}"/> 的三種內部狀態。
/// </summary>
/// <remarks>
/// <para>
/// 刻意將 <see cref="Uninitialized"/> 指定為 <c>0</c>，使 <c>default(Result&lt;T,TE&gt;)</c>
/// （struct 的全零初始化）自然落在此狀態，讓「未初始化」成為可被明確偵測的第一級狀態，
/// 而不是依賴對 <c>_error</c> 做 null 判斷來間接推論。
/// </para>
/// <para>
/// 這是本型別能同時支援參考型別與值型別 <c>TE</c> 的關鍵：先前的實作以 <c>_error is null</c>
/// 判斷未初始化，但在 <c>where TE : notnull</c> 之下 <c>TE?</c> 僅是可為 null 的標註而非
/// <see cref="Nullable{T}"/>，因此當 <c>TE</c> 為 enum 或 struct 時該判斷會被 JIT 常數摺疊為
/// <c>false</c>，使整套防護在該泛型具現化中靜默失效——例如 <c>default(Result&lt;User, UserError&gt;)</c>
/// 會偽裝成一個合法的 <c>Err(UserError.NotFound)</c>。改用明確的狀態欄位後，偵測對所有 <c>TE</c> 一致生效。
/// </para>
/// <para>
/// 使用 <see cref="byte"/> 作為基礎型別，佔用空間與原本的 <see cref="bool"/> 欄位相同，
/// 在所有實測過的具現化中 struct 大小完全不變（例如 <c>Result&lt;int, MyEnum&gt;</c> 為 12 bytes、
/// <c>Result&lt;Guid, string&gt;</c> 為 32 bytes），因此本修正的執行期成本為零。
/// </para>
/// </remarks>
internal enum ResultState : byte
{
    /// <summary>從未經由 <c>Ok</c> 或 <c>Err</c> 建構，即 <c>default(Result&lt;T,TE&gt;)</c>。</summary>
    Uninitialized = 0,

    /// <summary>成功，<c>_value</c> 有效。</summary>
    Ok = 1,

    /// <summary>失敗，<c>_error</c> 有效。</summary>
    Err = 2
}

/// <summary>
/// 表示一個操作的結果，可以是成功的值或錯誤資訊。
/// 用於取代 Exception 驅動的流程控制。
/// </summary>
/// <typeparam name="T">成功時回傳的值類型。</typeparam>
/// <typeparam name="TE">失敗時回傳的錯誤類型，必須為非 null。</typeparam>
/// <remarks>
/// <para><b>設計目的</b></para>
/// <para>
/// <see cref="Result{T,E}"/> 是一種函數式程式設計的基礎型別，用於明確表達「操作可能成功或失敗」的語意。
/// 相較於使用例外處理來控制流程，<see cref="Result{T,E}"/> 提供了以下優勢：
/// </para>
/// <list type="bullet">
///   <item><description>編譯時期強制處理錯誤情況，避免未處理的例外</description></item>
///   <item><description>零成本錯誤處理：錯誤路徑不需要堆疊展開（stack unwinding）</description></item>
///   <item><description>明確的 API 語意：函數簽章清楚表明可能的錯誤類型</description></item>
///   <item><description>支援函數式組合操作（Map、Bind），便於鏈式處理</description></item>
///   <item><description>支援 LINQ 查詢語法</description></item>
/// </list>
///
/// <para><b>效能特性</b></para>
/// <para>
/// 此型別為 <c>readonly struct</c>，具備以下效能優勢：
/// </para>
/// <list type="bullet">
///   <item><description>容器本身不需要獨立的 Heap 物件；實際儲存位置依擁有者而定，boxing 仍會配置。</description></item>
///   <item><description>AggressiveInlining 提示 JIT 考慮內聯，是否採用仍由 JIT 決定。</description></item>
///   <item><description>無例外開銷：錯誤處理不需要建立例外物件或展開堆疊</description></item>
/// </list>
///
/// <para><b>已知限制：<typeparamref name="T"/> 與 <typeparamref name="TE"/> 不可為相同型別</b></para>
/// <para>
/// 本型別同時提供 <c>implicit operator Result&lt;T,TE&gt;(T)</c> 與 <c>implicit operator Result&lt;T,TE&gt;(TE)</c>。
/// 在宣告端這是合法的（<typeparamref name="T"/> 與 <typeparamref name="TE"/> 是兩個不同的型別參數），
/// 但當兩者被具現化為<b>同一個</b>型別時（例如 <c>Result&lt;string, string&gt;</c>），這兩個運算子的簽章會完全重複，
/// 使用隱式轉換的程式碼會得到編譯錯誤 <c>CS0457（使用者定義的轉換模稜兩可）</c>。
/// </para>
/// <para>
/// 這是 C# 泛型的固有限制，無法在型別內部解決。<b>解法</b>是改用明確的工廠方法或
/// <see cref="Ok{T}"/>／<see cref="Err{TE}"/> 包裹記錄，兩者都不受影響：
/// </para>
/// <code>
/// // ✗ 無法編譯（CS0457）：T 與 TE 同為 string
/// Result&lt;string, string&gt; Bad(bool ok) => ok ? "value" : "error";
///
/// // ✓ 明確工廠方法
/// Result&lt;string, string&gt; Good1(bool ok)
///     => ok ? Result&lt;string, string&gt;.Ok("value") : Result&lt;string, string&gt;.Err("error");
///
/// // ✓ Ok/Err 包裹記錄（意圖更清楚，且仍可用隱式轉換）
/// Result&lt;string, string&gt; Good2(bool ok)
///     => ok ? new Ok&lt;string&gt;("value") : new Err&lt;string&gt;("error");
/// </code>
/// <para>
/// 若你的錯誤型別本來就是 <c>string</c>，更推薦定義一個專用的錯誤型別（enum、record 或
/// <c>readonly record struct</c>）——這不僅避開本限制，也讓錯誤在型別系統中有明確語意。
/// </para>
///
/// <para><b>何時使用 Result vs Exception</b></para>
/// <list type="bullet">
///   <item><description><b>使用 Result</b>：預期會發生的業務錯誤（驗證失敗、找不到資料、業務規則違反）</description></item>
///   <item><description><b>使用 Exception</b>：程式錯誤或不可預期的系統錯誤（NullReferenceException、OutOfMemoryException）</description></item>
/// </list>
///
/// <para><b>使用範例</b></para>
/// <code>
/// // 定義錯誤類型
/// public enum UserError { NotFound, Inactive, InsufficientBalance }
///
/// // 回傳 Result 的方法
/// Result&lt;User, UserError&gt; GetActiveUser(Guid id)
/// {
///     var user = _repository.Find(id);
///     if (user is null) return UserError.NotFound;
///     if (!user.IsActive) return UserError.Inactive;
///     return user;
/// }
///
/// // 使用 Match 處理結果
/// var message = GetActiveUser(userId).Match(
///     ok: user => "歡迎，" + user.Name + "！",
///     err: error => error switch
///     {
///         UserError.NotFound => "使用者不存在",
///         UserError.Inactive => "帳號已停用",
///         _ => "未知錯誤"
///     }
/// );
///
/// // 使用 LINQ 查詢語法
/// var balance = from user in GetActiveUser(userId)
///               from account in GetAccount(user.AccountId)
///               select account.Balance;
/// </code>
/// </remarks>
public readonly struct Result<T, TE> : IEquatable<Result<T, TE>>, IComparable<Result<T, TE>>, IComparable where TE : notnull where T : notnull
{
    /// <summary>
    /// 成功時的內部值；失敗或未初始化時為 <c>default</c>。
    /// </summary>
    /// <remarks>
    /// 型別為 <c>T?</c> 是為了配合 <see cref="IsOk"/> 上的 <see cref="MemberNotNullWhenAttribute"/>：
    /// 當 <see cref="IsOk"/> 為 <c>true</c> 時，編譯器會將本欄位視為已確定非 null，讀取端不需要 <c>!</c> 運算子。
    /// </remarks>
    private readonly T? _value;

    /// <summary>
    /// 失敗時的內部錯誤；成功或未初始化時為 <c>default</c>。
    /// </summary>
    /// <remarks>
    /// 型別為 <c>TE?</c> 同樣是為了配合 <see cref="IsOk"/> 上的 <see cref="MemberNotNullWhenAttribute"/>。
    /// </remarks>
    private readonly TE? _error;

    /// <summary>
    /// 目前的狀態：未初始化、成功或失敗。
    /// </summary>
    /// <remarks>
    /// 取代先前的 <c>bool IsOk</c> 支援欄位。三態設計讓 <c>default(Result&lt;T,TE&gt;)</c>
    /// 能與「錯誤值恰好等於 <c>default(TE)</c> 的合法 Err」明確區分，詳見 <see cref="ResultState"/>。
    /// </remarks>
    private readonly ResultState _state;

    /// <summary>
    /// 取得一個值，指出操作是否成功。
    /// </summary>
    [MemberNotNullWhen(true, nameof(_value))]
    [MemberNotNullWhen(false, nameof(_error))]
    public bool IsOk
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get => _state == ResultState.Ok;
    }

    /// <summary>
    /// 取得一個值，指出操作是否失敗。
    /// </summary>
    /// <remarks>
    /// 定義為「非 Ok」而非「等於 <see cref="ResultState.Err"/>」，因此未初始化的 Result 其
    /// <see cref="IsErr"/> 仍為 <c>true</c>，維持與先前版本一致的語意。
    /// 但要注意此時 <see cref="UnwrapErr"/>／<see cref="TryGetErr"/> 會拋出 <see cref="InvalidOperationException"/>——
    /// 若需要主動且安全地偵測未初始化狀態，請改用 <see cref="IsUninitialized"/>。
    /// </remarks>
    [MemberNotNullWhen(true, nameof(_error))]
    [MemberNotNullWhen(false, nameof(_value))]
    public bool IsErr
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get => _state != ResultState.Ok;
    }

    /// <summary>
    /// 取得一個值，指出此 <see cref="Result{T,TE}"/> 是否處於「未初始化」狀態——
    /// 即由 <c>default(Result&lt;T,TE&gt;)</c>、陣列配置或未指派的欄位產生，從未經過
    /// <see cref="Ok(T)"/> 或 <see cref="Err(TE)"/> 建構。
    /// </summary>
    /// <value>若從未經由工廠方法建構則為 <c>true</c>；否則為 <c>false</c>。</value>
    /// <remarks>
    /// <para>
    /// 這是唯一能<b>安全</b>偵測未初始化狀態的成員：<see cref="IsErr"/> 對未初始化同樣回傳 <c>true</c>
    /// （為維持與舊版一致的語意），但緊接著呼叫 <see cref="UnwrapErr"/> 或 <see cref="TryGetErr"/>
    /// 會拋出 <see cref="InvalidOperationException"/>。若你的程式碼可能接收到未初始化的 Result
    /// （例如來自 <c>new Result&lt;T,TE&gt;[n]</c> 或反序列化），請先以本屬性判斷。
    /// </para>
    /// <code>
    /// if (result.IsUninitialized)
    /// {
    ///     // 呼叫端的 bug：這個 Result 從未被賦值
    /// }
    /// else if (result.TryGetErr(out var error))
    /// {
    ///     // 真正的業務錯誤
    /// }
    /// </code>
    /// <para>
    /// 本屬性與 <see cref="Equals(Result{T,TE})"/>、<see cref="GetHashCode"/>、<see cref="ToString"/>
    /// 同屬「不會對未初始化狀態拋出例外」的成員。
    /// </para>
    /// </remarks>
    public bool IsUninitialized
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get => _state == ResultState.Uninitialized;
    }

    #region Contains / Conditional Checks

    /// <summary>
    /// 檢查 Result 是否為成功且包含指定的值。
    /// </summary>
    /// <param name="value">要檢查的值。</param>
    /// <returns>若成功且值等於 <paramref name="value"/> 則為 <c>true</c>；否則為 <c>false</c>。</returns>
    /// <remarks>
    /// <para><b>適用情境</b></para>
    /// <para>當你需要快速驗證結果是否為特定成功值時使用。</para>
    /// </remarks>
    /// <example>
    /// <code>
    /// var ok = Result&lt;int, string&gt;.Ok(42);
    /// var err = Result&lt;int, string&gt;.Err("error");
    ///
    /// Console.WriteLine(ok.Contains(42));   // true
    /// Console.WriteLine(ok.Contains(100));  // false
    /// Console.WriteLine(err.Contains(42));  // false
    /// </code>
    /// </example>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool Contains(T value)
    {
        ThrowIfUninitialized();
        return IsOk && EqualityComparer<T>.Default.Equals(_value, value);
    }

    /// <summary>
    /// 檢查 Result 是否為失敗且包含指定的錯誤。
    /// </summary>
    /// <param name="error">要檢查的錯誤。</param>
    /// <returns>若失敗且錯誤等於 <paramref name="error"/> 則為 <c>true</c>；否則為 <c>false</c>。</returns>
    /// <remarks>
    /// <para><b>適用情境</b></para>
    /// <para>當你需要快速驗證結果是否為特定錯誤時使用。</para>
    /// </remarks>
    /// <example>
    /// <code>
    /// var err = Result&lt;int, string&gt;.Err("not found");
    ///
    /// if (err.ContainsErr("not found"))
    /// {
    ///     // Handle specific error
    /// }
    /// </code>
    /// </example>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool ContainsErr(TE error)
    {
        ThrowIfUninitialized();
        return IsErr && EqualityComparer<TE>.Default.Equals(_error, error);
    }

    /// <summary>
    /// 若成功且符合條件則回傳 true。
    /// </summary>
    /// <param name="predicate">要檢查的條件。</param>
    /// <returns>若成功且 <paramref name="predicate"/> 回傳 <c>true</c> 則為 <c>true</c>；否則為 <c>false</c>。</returns>
    /// <remarks>
    /// <para><b>適用情境</b></para>
    /// <para>當你需要對成功值進行條件判斷，且希望失敗結果視為不符合條件時使用。</para>
    /// </remarks>
    /// <example>
    /// <code>
    /// var result = GetUser(id);
    ///
    /// // 檢查使用者是否為活躍狀態，若取得失敗則視為不活躍
    /// if (result.IsOkAnd(u => u.IsActive))
    /// {
    ///     // 操作成功且使用者為活躍狀態
    /// }
    /// </code>
    /// </example>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool IsOkAnd(Func<T, bool> predicate)
    {
        ThrowIfUninitialized();
        return IsOk && predicate(_value);
    }

    /// <summary>
    /// 若失敗且符合條件則回傳 true。
    /// </summary>
    /// <param name="predicate">要檢查的條件。</param>
    /// <returns>若失敗且 <paramref name="predicate"/> 回傳 <c>true</c> 則為 <c>true</c>；否則為 <c>false</c>。</returns>
    /// <remarks>
    /// <para><b>適用情境</b></para>
    /// <para>當你需要對錯誤進行分類或條件判斷時使用。</para>
    /// </remarks>
    /// <example>
    /// <code>
    /// var result = FetchData();
    ///
    /// // 僅針對超時錯誤進行重試
    /// if (result.IsErrAnd(e => e is TimeoutException))
    /// {
    ///     Retry();
    /// }
    /// </code>
    /// </example>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool IsErrAnd(Func<TE, bool> predicate)
    {
        ThrowIfUninitialized();
        return IsErr && predicate(_error);
    }

    #endregion

    /// <summary>
    /// 建立一個代表成功的 <see cref="Result{T,TE}"/>（Ok 狀態）。這是 <see cref="Ok(T)"/> 靜態工廠方法背後實際呼叫的私有建構子。
    /// </summary>
    /// <param name="value">成功的值。</param>
    /// <exception cref="ArgumentNullException">當成功值為 null 時擲出。</exception>
    /// <remarks>
    /// 與失敗通道一致，執行期拒絕 null，確保 TryGetOk、Unwrap 與 ToOption 的非 null 契約。
    /// 泛型 notnull 約束只是編譯期警告，無法防止停用 nullable 檢查的呼叫端帶入 null；
    /// 當 <typeparamref name="T"/> 為參考型別時，<c>default(Ok&lt;T&gt;)</c> 的 <c>Value</c> 也會是 null。
    /// </remarks>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private Result(T value)
    {
        if (value is null)
        {
            ResultThrowHelper.ThrowNullValue();
        }
        _value = value;
        _error = default;
        _state = ResultState.Ok;
    }

    /// <summary>
    /// 建立一個代表失敗的 <see cref="Result{T,TE}"/>（Err 狀態）。這是 <see cref="Err(TE)"/> 靜態工廠方法背後實際呼叫的私有建構子。
    /// </summary>
    /// <param name="error">失敗的錯誤資訊，不可為 <c>null</c>。</param>
    /// <exception cref="ArgumentNullException">當 <paramref name="error"/> 為 <c>null</c> 時擲出。</exception>
    /// <remarks>
    /// 強制 <paramref name="error"/> 不可為 <c>null</c> 是為了避免建立出「失敗但沒有錯誤資訊」的 Result；
    /// 未初始化狀態的偵測則由獨立的 <see cref="_state"/> 欄位負責，兩者不再互相耦合。
    /// </remarks>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private Result(TE error)
    {
        ArgumentNullException.ThrowIfNull(error);
        _value = default;
        _error = error;
        _state = ResultState.Err;
    }

    /// <summary>
    /// 檢查目前的 <see cref="Result{T,TE}"/> 是否處於「未初始化」狀態（即透過 <c>default(Result&lt;T,TE&gt;)</c> 或陣列/欄位預設值產生，
    /// 從未經過 <see cref="Ok(T)"/> 或 <see cref="Err(TE)"/> 建構），若是則拋出例外。
    /// </summary>
    /// <exception cref="InvalidOperationException">當偵測到未初始化狀態時擲出。</exception>
    /// <remarks>
    /// <para>
    /// 每個會讀取 <c>_value</c>／<c>_error</c> 的公開成員都會在開頭呼叫本方法作為防護，<see cref="Deconstruct"/> 亦然。
    /// 唯一的例外是 <see cref="Equals(Result{T,TE})"/>、<see cref="GetHashCode"/>、<see cref="ToString"/> 與
    /// <see cref="IsUninitialized"/>——這幾個成員刻意不呼叫本方法，詳見 <see cref="Equals(Result{T,TE})"/> 的備註。
    /// </para>
    /// <para>
    /// 判斷式直接比對 <see cref="_state"/>，因此對參考型別與值型別的 <typeparamref name="TE"/> 一致生效。
    /// </para>
    /// </remarks>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void ThrowIfUninitialized()
    {
        if (_state == ResultState.Uninitialized)
        {
            ThrowUninitializedException();
        }
    }

    /// <summary>
    /// 擲出代表「Result 處於未初始化狀態」的 <see cref="InvalidOperationException"/>，供 <see cref="ThrowIfUninitialized"/>
    /// 與 <see cref="CompareTo(Result{T,TE})"/>（比較 <c>other</c> 是否未初始化時）共用。
    /// </summary>
    /// <exception cref="InvalidOperationException">一律擲出。</exception>
    /// <remarks>
    /// 標記為 <see cref="MethodImplOptions.NoInlining"/>：呼叫端（<see cref="ThrowIfUninitialized"/> 及其所有
    /// <see cref="MethodImplOptions.AggressiveInlining"/> 的使用者）屬於熱路徑，若讓「建立例外物件」這段冷路徑 IL
    /// 被內聯進每一個呼叫點，會撐大方法體積並反過來使外層方法超過 JIT 的內聯門檻。
    /// 這與 .NET runtime 自身 <c>ThrowHelper</c> 的做法一致。
    /// </remarks>
    [DoesNotReturn]
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void ThrowUninitializedException()
        => throw new InvalidOperationException("Result is in an uninitialized state (default struct).");

    #region Factory Methods

    /// <summary>
    /// 創建一個代表成功的結果。
    /// </summary>
    /// <param name="value">非 null 的成功值。</param>
    /// <returns>包含成功值的 Result。</returns>
    /// <exception cref="ArgumentNullException">當 <paramref name="value"/> 為 null 時擲出。</exception>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Result<T, TE> Ok(T value) => new(value);

    /// <summary>
    /// 創建一個代表失敗的結果。
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Result<T, TE> Err(TE error) => new(error);

    #endregion

    #region Implicit Operators

    /// <summary>
    /// 允許將成功的值隱式轉換為 <see cref="Result{T,E}"/>。
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static implicit operator Result<T, TE>(T value) => Ok(value);

    /// <summary>
    /// 允許將錯誤值隱式轉換為 <see cref="Result{T,E}"/>。
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static implicit operator Result<T, TE>(TE error) => Err(error);

    /// <summary>
    /// 允許將 <see cref="Ok{T}"/> 隱式轉換為 <see cref="Result{T,E}"/>。
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static implicit operator Result<T, TE>(Ok<T> ok) => Ok(ok.Value);

    /// <summary>
    /// 允許將 <see cref="Err{TE}"/> 隱式轉換為 <see cref="Result{T,E}"/>。
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static implicit operator Result<T, TE>(Err<TE> err) => Err(err.Error);

    #endregion

    #region Match

    /// <summary>
    /// 根據操作是否成功，執行對應的委派並回傳結果。
    /// </summary>
    /// <typeparam name="TResult">回傳值的類型。</typeparam>
    /// <param name="ok">成功時執行的函數。</param>
    /// <param name="err">失敗時執行的函數。</param>
    /// <returns>執行對應委派後產生的結果。</returns>
    /// <remarks>
    /// <para><b>適用情境</b></para>
    /// <para>當你需要根據結果將流程分岔，並將兩種結果統一轉換為同一種型別（例如回傳 HTTP Response）時使用。</para>
    /// </remarks>
    /// <example>
    /// <code>
    /// // 將結果轉換為 HTTP 狀態碼與訊息
    /// var response = result.Match(
    ///     ok: user => Ok(new { user.Id, user.Name }),
    ///     err: error => BadRequest(new { Error = error })
    /// );
    /// </code>
    /// </example>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public TResult Match<TResult>(Func<T, TResult> ok, Func<TE, TResult> err)
    {
        ThrowIfUninitialized();
        return IsOk ? ok(_value) : err(_error);
    }

    /// <summary>
    /// 根據操作是否成功，執行對應的委派（無回傳值版本）。
    /// </summary>
    /// <param name="ok">成功時執行的動作。</param>
    /// <param name="err">失敗時執行的動作。</param>
    /// <remarks>
    /// <para><b>適用情境</b></para>
    /// <para>當你只需要執行副作用（如 Console.WriteLine），不需要回傳值時使用。</para>
    /// </remarks>
    /// <example>
    /// <code>
    /// result.Match(
    ///     ok: value => Console.WriteLine($"Success: {value}"),
    ///     err: error => Console.WriteLine($"Error: {error}")
    /// );
    /// </code>
    /// </example>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Match(Action<T> ok, Action<TE> err)
    {
        ThrowIfUninitialized();
        if (IsOk)
        {
            ok(_value);
        }
        else
        {
            err(_error);
        }
    }

    #endregion

    #region Map / MapErr

    /// <summary>
    /// 如果成功，則映射成功的值。
    /// </summary>
    /// <typeparam name="TU">轉換後的類型。</typeparam>
    /// <param name="mapper">映射函數。</param>
    /// <returns>若原先為成功，回傳轉換後的新 Result；若失敗則保留原錯誤。</returns>
    /// <remarks>
    /// <para><b>適用情境</b></para>
    /// <para>當你需要對成功的值進行轉換（例如資料格式轉換、數學運算），且轉換過程**不會失敗**時使用。</para>
    /// </remarks>
    /// <example>
    /// <code>
    /// // 將 User 物件轉換為 UserDto
    /// Result&lt;UserDto, Error&gt; dtoResult = userResult.Map(user => user.ToDto());
    /// </code>
    /// </example>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Result<TU, TE> Map<TU>(Func<T, TU> mapper) where TU : notnull
    {
        ThrowIfUninitialized();
        return IsOk ? Result<TU, TE>.Ok(mapper(_value)) : Result<TU, TE>.Err(_error);
    }

    /// <summary>
    /// 如果失敗，則映射錯誤的值。
    /// </summary>
    /// <typeparam name="TF">轉換後的錯誤類型。</typeparam>
    /// <param name="mapper">錯誤映射函數。</param>
    /// <returns>若原先為失敗，回傳轉換後錯誤的新 Result；若成功則保留原值。</returns>
    /// <remarks>
    /// <para><b>適用情境</b></para>
    /// <para>當你需要轉換錯誤類型以符合介面要求（例如將 DomainError 轉換為 ApiError）時使用。</para>
    /// </remarks>
    /// <example>
    /// <code>
    /// // 將底層資料庫錯誤轉換為高層應用錯誤
    /// var apiResult = dbResult.MapErr(dbErr => new ApiError(dbErr.Code));
    /// </code>
    /// </example>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Result<T, TF> MapErr<TF>(Func<TE, TF> mapper) where TF : notnull
    {
        ThrowIfUninitialized();
        return IsOk ? Result<T, TF>.Ok(_value) : Result<T, TF>.Err(mapper(_error));
    }

    #endregion

    #region Bind

    /// <summary>成功時以顯式狀態映射值，讓 static lambda 不必捕獲區域變數。</summary>
    /// <typeparam name="TU">映射後的值型別。</typeparam>
    /// <typeparam name="TState">呼叫端狀態的型別。</typeparam>
    /// <param name="state">傳給映射函數的狀態。</param>
    /// <param name="mapper">接收值與狀態的映射函數。</param>
    /// <returns>成功時回傳映射結果，失敗時保留原錯誤。</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Result<TU, TE> Map<TU, TState>(TState state, Func<T, TState, TU> mapper) where TU : notnull
    {
        ThrowIfUninitialized();
        return IsOk ? Result<TU, TE>.Ok(mapper(_value, state)) : Result<TU, TE>.Err(_error);
    }

    /// <summary>
    /// 如果成功，則將其映射到另一個 <see cref="Result{U,E}"/>。
    /// </summary>
    /// <typeparam name="TU">轉換後的類型。</typeparam>
    /// <param name="binder">回傳 Result 的映射函數。</param>
    /// <returns>若原先為成功，回傳 binder 的執行結果；若失敗則保留原錯誤。</returns>
    /// <remarks>
    /// <para><b>適用情境</b></para>
    /// <para>
    /// 當你需要串接多個**可能失敗**的操作時使用。這是「鐵路導向程式設計（ROP）」的核心方法。
    /// 例如：驗證輸入 -> 查詢資料庫 -> 執行業務邏輯。任一步驟失敗都會中斷流程並回傳錯誤。
    /// </para>
    /// </remarks>
    /// <example>
    /// <code>
    /// // 驗證輸入，成功後查詢使用者，再計算權限
    /// var result = ValidateInput(input)
    ///     .Bind(validInput => GetUser(validInput.UserId))
    ///     .Bind(user => CalculatePermission(user));
    /// </code>
    /// </example>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Result<TU, TE> Bind<TU>(Func<T, Result<TU, TE>> binder) where TU : notnull
    {
        ThrowIfUninitialized();
        return IsOk ? binder(_value) : Result<TU, TE>.Err(_error);
    }

    #endregion

    #region Or / OrElse

    /// <summary>
    /// 如果失敗，則回傳替代的 Result。
    /// </summary>
    /// <param name="other">替代的 Result。</param>
    /// <returns>若成功則回傳自身；若失敗則回傳 <paramref name="other"/>。</returns>
    /// <exception cref="InvalidOperationException">
    /// 當<b>自身或</b> <paramref name="other"/> 處於未初始化狀態時擲出。
    /// </exception>
    /// <remarks>
    /// <para><b>適用情境</b></para>
    /// <para>當你有備用的資料來源（如快取失敗則查資料庫），且備用來源的代價較低（因為 <paramref name="other"/> 會被立即求值）時使用。</para>
    /// <para><b>為什麼連 <paramref name="other"/> 也要驗證</b></para>
    /// <para>
    /// 與 <see cref="CompareTo(Result{T,TE})"/> 一致，兩個運算元都必須是已初始化的 Result。
    /// 若只驗證自身，<c>Err(x).Or(default)</c> 會讓一個未初始化的 Result 從組合子「流出」，
    /// 在遠離錯誤來源的後續呼叫點才爆炸——那正是三態設計要消滅的除錯困境。
    /// 驗證是無條件的（即使自身為 Ok、<paramref name="other"/> 用不到），因為傳入未初始化的
    /// Result 本身就是呼叫端的 bug，愈早失敗愈好；<paramref name="other"/> 反正也是立即求值的。
    /// </para>
    /// </remarks>
    /// <example>
    /// <code>
    /// // 嘗試從主庫讀取，失敗則從備庫讀取
    /// var result = ReadPrimary().Or(ReadSecondary());
    /// </code>
    /// </example>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Result<T, TE> Or(in Result<T, TE> other)
    {
        ThrowIfUninitialized();
        other.ThrowIfUninitialized();
        return IsOk ? this : other;
    }

    /// <summary>
    /// 如果失敗，則執行工廠函數取得替代的 Result（惰性求值）。
    /// </summary>
    /// <param name="factory">產生替代 Result 的工廠函數，接收當前錯誤作為參數。</param>
    /// <returns>若成功則回傳自身；若失敗則回傳工廠函數的結果。</returns>
    /// <remarks>
    /// <para><b>適用情境</b></para>
    /// <para>
    /// 類似 <see cref="Or"/>，但備用操作代價較高（如 API 呼叫）或需要根據錯誤訊息決定策略時使用。
    /// </para>
    /// </remarks>
    /// <example>
    /// <code>
    /// // 嘗試從快取讀取，失敗則從資料庫查詢（資料庫查詢僅在快取失敗時執行）
    /// var result = GetFromCache(key)
    ///     .OrElse(err => GetFromDatabase(key));
    /// </code>
    /// </example>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Result<T, TE> OrElse(Func<TE, Result<T, TE>> factory)
    {
        ThrowIfUninitialized();
        return IsOk ? this : factory(_error);
    }

    #endregion

    #region Tap / TapErr

    /// <summary>
    /// 如果成功，則執行指定的動作（不改變 Result）。
    /// </summary>
    /// <param name="action">要執行的動作。</param>
    /// <returns>原始 Result，用於鏈式呼叫。</returns>
    /// <remarks>
    /// <para><b>適用情境</b></para>
    /// <para>用於執行副作用，如記錄日誌（Logging）、發送通知，而不干擾主要的業務流程。</para>
    /// </remarks>
    /// <example>
    /// <code>
    /// // 成功時記錄日誌
    /// var result = ProcessOrder(order)
    ///     .Tap(order => _logger.LogInformation("Order processed: {Id}", order.Id));
    /// </code>
    /// </example>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Result<T, TE> Tap(Action<T> action)
    {
        ThrowIfUninitialized();
        if (IsOk)
        {
            action(_value);
        }

        return this;
    }

    /// <summary>
    /// 如果失敗，則執行指定的動作（不改變 Result）。
    /// </summary>
    /// <param name="action">要執行的動作。</param>
    /// <returns>原始 Result，用於鏈式呼叫。</returns>
    /// <remarks>
    /// <para><b>適用情境</b></para>
    /// <para>用於記錄錯誤日誌或執行失敗後的清理工作，而不改變錯誤結果。</para>
    /// </remarks>
    /// <example>
    /// <code>
    /// // 失敗時記錄錯誤
    /// var result = ProcessOrder(order)
    ///     .TapErr(err => _logger.LogError("Order processing failed: {Error}", err));
    /// </code>
    /// </example>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Result<T, TE> TapErr(Action<TE> action)
    {
        ThrowIfUninitialized();

        if (!IsOk)
        {
            action(_error);
        }

        return this;
    }

    #endregion

    #region Unwrap

    /// <summary>
    /// 嘗試取出成功的值，類似 C# 的 TryParse 模式。
    /// </summary>
    /// <param name="value">若成功則輸出該值；若失敗則輸出 default。</param>
    /// <returns>若成功則為 <c>true</c>；若失敗則為 <c>false</c>。</returns>
    /// <remarks>
    /// <para><b>適用情境</b></para>
    /// <para>當你只關心成功值，且希望使用類似 <c>if (TryParse(...))</c> 的語法結構時使用。</para>
    /// </remarks>
    /// <example>
    /// <code>
    /// if (result.TryGetOk(out var user))
    /// {
    ///     Console.WriteLine($"Found user: {user.Name}");
    /// }
    /// </code>
    /// </example>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool TryGetOk([MaybeNullWhen(false)] out T value)
    {
        ThrowIfUninitialized();

        if (IsOk)
        {
            value = _value;
            return true;
        }

        value = default;
        return false;
    }

    /// <summary>
    /// 嘗試取出成功的值與錯誤資訊，類似 Rust 的 <c>let Ok(x) = result else { ... }</c> 模式。
    /// </summary>
    /// <param name="value">若成功則輸出該值；若失敗則輸出 default。</param>
    /// <param name="error">若失敗則輸出錯誤；若成功則輸出 default。</param>
    /// <returns>若成功則為 <c>true</c>；若失敗則為 <c>false</c>。</returns>
    /// <remarks>
    /// <para><b>適用情境</b></para>
    /// <para>
    /// 推薦用於 guard clause（守衛子句）。若失敗則立即處理錯誤並返回，若成功則繼續執行，
    /// 這樣可以減少巢狀結構（Arrow code）。
    /// </para>
    /// </remarks>
    /// <example>
    /// <code>
    /// // Guard clause 模式
    /// if (!result.TryGetOk(out var user, out var error))
    /// {
    ///     return BadRequest(error); // 失敗分支
    /// }
    ///
    /// // 成功分支，此處 user 保證有值
    /// return Ok(user);
    /// </code>
    /// </example>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool TryGetOk(
        [MaybeNullWhen(false)] out T value,
        [MaybeNullWhen(true)] out TE error)
    {
        ThrowIfUninitialized();

        if (IsOk)
        {
            value = _value;
            error = default;
            return true;
        }

        value = default;
        error = _error;
        return false;
    }

    /// <summary>
    /// 嘗試取出錯誤資訊，類似 C# 的 TryParse 模式。
    /// </summary>
    /// <param name="error">若失敗則輸出錯誤；若成功則輸出 default。</param>
    /// <returns>若失敗則為 <c>true</c>；若成功則為 <c>false</c>。</returns>
    /// <remarks>
    /// <para><b>適用情境</b></para>
    /// <para>當你只關心錯誤處理，或者想使用 Guard clause 儘早處理錯誤時使用。</para>
    /// </remarks>
    /// <example>
    /// <code>
    /// // Guard clause: 若有錯誤則處理並返回
    /// if (result.TryGetErr(out var err))
    /// {
    ///     _logger.LogError("Failed: {Error}", err);
    ///     return;
    /// }
    /// // 此處保證成功
    /// var value = result.Unwrap();
    /// </code>
    /// </example>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool TryGetErr([MaybeNullWhen(false)] out TE error)
    {
        ThrowIfUninitialized();

        if (!IsOk)
        {
            error = _error;
            return true;
        }

        error = default;
        return false;
    }

    /// <summary>
    /// 取出成功的值。若為失敗則拋出例外。
    /// </summary>
    /// <remarks>
    /// <para><b>適用情境</b></para>
    /// <para>僅在**非常確定**結果不可能失敗，或者失敗時應該視為程式 bug（拋出例外）的情況下使用。</para>
    /// <para><b>安全性提醒</b>：失敗時擲出的 <see cref="InvalidOperationException"/> 訊息預設會包含
    /// <c>_error</c>（即 <typeparamref name="TE"/>）的 <c>ToString()</c> 結果。若 <typeparamref name="TE"/> 可能承載敏感資訊
    /// （例如包裝了含使用者輸入的驗證錯誤、或含連線字串片段的例外），該內容可能經由未攔截例外流入記錄檔、
    /// 遙測系統或錯誤回應。若有此疑慮，請改用 <see cref="Expect(string)"/> 並提供不含敏感內容的自訂訊息。</para>
    /// </remarks>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public T Unwrap()
    {
        ThrowIfUninitialized();
        return IsOk ? _value : ThrowErrException();
    }

    /// <summary>
    /// 取出成功的值。若為失敗則回傳指定的預設值。
    /// </summary>
    /// <remarks>
    /// <para><b>適用情境</b></para>
    /// <para>當失敗時可以安全地使用預設值替代（例如設定預設參數、降級處理）時使用。</para>
    /// </remarks>
    /// <example>
    /// <code>
    /// // 讀取設定失敗則使用預設逾時時間
    /// var timeout = GetConfig("Timeout").UnwrapOr(30);
    /// </code>
    /// </example>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public T UnwrapOr(T defaultValue)
    {
        ThrowIfUninitialized();
        return IsOk ? _value : defaultValue;
    }

    /// <summary>
    /// 取出成功的值。若為失敗則執行工廠函數取得預設值（惰性求值）。
    /// </summary>
    /// <remarks>
    /// <para><b>適用情境</b></para>
    /// <para>類似 <see cref="UnwrapOr"/>，但預設值的產生代價較高，或需要根據錯誤內容決定預設值時使用。</para>
    /// </remarks>
    /// <example>
    /// <code>
    /// var value = result.UnwrapOrElse(err =>
    /// {
    ///     _logger.LogWarning("Fallback due to: {Error}", err);
    ///     return ComputeExpensiveDefault();
    /// });
    /// </code>
    /// </example>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public T UnwrapOrElse(Func<TE, T> factory)
    {
        ThrowIfUninitialized();
        return IsOk ? _value : factory(_error);
    }

    /// <summary>
    /// 取出成功的值。若為失敗則拋出包含自定義訊息的例外。
    /// </summary>
    /// <remarks>
    /// <para><b>適用情境</b></para>
    /// <para>類似 <see cref="Unwrap"/>，但希望能提供更清楚的錯誤訊息以便除錯；
    /// 由於 <paramref name="message"/> 完全由呼叫端控制，這也是當 <typeparamref name="TE"/> 可能承載敏感資訊時，
    /// 相對 <see cref="Unwrap"/> 更安全的選擇。</para>
    /// </remarks>
    /// <example>
    /// <code>
    /// var config = LoadConfig().Expect("設定檔載入失敗，無法啟動系統");
    /// </code>
    /// </example>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public T Expect(string message)
    {
        ThrowIfUninitialized();
        return IsOk ? _value : ThrowErrException(message);
    }

    /// <summary>
    /// 取出錯誤資訊。若為成功則拋出例外。
    /// </summary>
    /// <remarks>
    /// <para><b>適用情境</b></para>
    /// <para>通常用於測試程式碼，驗證某個操作是否如預期般失敗。</para>
    /// <para><b>安全性提醒</b>：成功時擲出的 <see cref="InvalidOperationException"/> 訊息預設會包含
    /// <c>_value</c>（即 <typeparamref name="T"/>）的 <c>ToString()</c> 結果，若 <typeparamref name="T"/> 可能承載敏感資訊，
    /// 請改用 <see cref="ExpectErr(string)"/> 並提供不含敏感內容的自訂訊息。</para>
    /// </remarks>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public TE UnwrapErr()
    {
        ThrowIfUninitialized();
        return IsErr ? _error : ThrowOkException();
    }

    /// <summary>
    /// 取出錯誤資訊。若為成功則拋出包含自定義訊息的例外。
    /// </summary>
    /// <remarks>
    /// <para><b>適用情境</b></para>
    /// <para>通常用於測試程式碼，驗證某個操作是否如預期般失敗，並提供清楚的測試失敗訊息；
    /// 由於 <paramref name="message"/> 完全由呼叫端控制，這也是當 <typeparamref name="T"/> 可能承載敏感資訊時，
    /// 相對 <see cref="UnwrapErr"/> 更安全的選擇。</para>
    /// </remarks>
    /// <example>
    /// <code>
    /// var error = result.ExpectErr("此操作應該要失敗但卻成功了");
    /// </code>
    /// </example>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public TE ExpectErr(string message)
    {
        ThrowIfUninitialized();
        return IsErr ? _error : ThrowOkException(message);
    }

    /// <summary>
    /// 擲出代表「Result 為 Err，無法取出成功值」的 <see cref="InvalidOperationException"/>，供 <see cref="Unwrap"/> 與 <see cref="Expect(string)"/> 共用。
    /// </summary>
    /// <param name="message">
    /// 自訂錯誤訊息；若為 <c>null</c>（即 <see cref="Unwrap"/> 呼叫此方法時的情況），
    /// 則使用內嵌 <c>_error</c>（<typeparamref name="TE"/> 的 <c>ToString()</c> 結果）的預設文字。
    /// 若 <typeparamref name="TE"/> 可能承載敏感資訊，請透過 <see cref="Expect(string)"/> 提供固定訊息以避免走到此預設值，
    /// 詳見 <see cref="Unwrap"/> 的安全性提醒。
    /// </param>
    /// <returns>本方法一律拋出例外，不會實際回傳；回傳型別 <typeparamref name="T"/> 僅用於讓呼叫端能以運算式形式使用（<c>IsOk ? _value : ThrowErrException()</c>）。</returns>
    /// <exception cref="InvalidOperationException">一律擲出。</exception>
    /// <remarks>標記為 <see cref="MethodImplOptions.NoInlining"/>，理由同 <see cref="ThrowUninitializedException"/>。</remarks>
    [DoesNotReturn]
    [MethodImpl(MethodImplOptions.NoInlining)]
    private T ThrowErrException(string? message = null)
        => throw new InvalidOperationException(message ?? $"Result is Err: {_error}");

    /// <summary>
    /// 擲出代表「Result 為 Ok，無法取出錯誤值」的 <see cref="InvalidOperationException"/>，供 <see cref="UnwrapErr"/> 與 <see cref="ExpectErr(string)"/> 共用。
    /// </summary>
    /// <param name="message">
    /// 自訂錯誤訊息；若為 <c>null</c>（即 <see cref="UnwrapErr"/> 呼叫此方法時的情況），
    /// 則使用內嵌 <c>_value</c>（<typeparamref name="T"/> 的 <c>ToString()</c> 結果）的預設文字。
    /// 若 <typeparamref name="T"/> 可能承載敏感資訊，請透過 <see cref="ExpectErr(string)"/> 提供固定訊息以避免走到此預設值，
    /// 詳見 <see cref="UnwrapErr"/> 的安全性提醒。
    /// </param>
    /// <returns>本方法一律拋出例外，不會實際回傳；回傳型別 <typeparamref name="TE"/> 僅用於讓呼叫端能以運算式形式使用（<c>IsErr ? _error : ThrowOkException()</c>）。</returns>
    /// <exception cref="InvalidOperationException">一律擲出。</exception>
    /// <remarks>標記為 <see cref="MethodImplOptions.NoInlining"/>，理由同 <see cref="ThrowUninitializedException"/>。</remarks>
    [DoesNotReturn]
    [MethodImpl(MethodImplOptions.NoInlining)]
    private TE ThrowOkException(string? message = null)
        => throw new InvalidOperationException(message ?? $"Result is Ok: {_value}");

    #endregion

    #region ToOption / Err

    /// <summary>
    /// 將 Result 轉換為 Option，只保留成功的值（丟棄錯誤資訊）。
    /// </summary>
    /// <remarks>
    /// <para><b>適用情境</b></para>
    /// <para>當你只關心操作是否成功，而不關心失敗的具體原因時使用。</para>
    /// </remarks>
    /// <example>
    /// <code>
    /// var maybeUser = GetUser(id).ToOption();
    /// // maybeUser 為 Option&lt;User&gt;
    /// </code>
    /// </example>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Option<T> ToOption()
    {
        ThrowIfUninitialized();
        return IsOk ? Option<T>.Some(_value) : Option<T>.None;
    }

    /// <summary>
    /// 將 Result 轉換為 Option，只保留錯誤資訊（丟棄成功值）。
    /// </summary>
    /// <remarks>
    /// <para><b>適用情境</b></para>
    /// <para>當你需要收集錯誤列表，或者只關心操作失敗的狀況時使用。</para>
    /// </remarks>
    /// <example>
    /// <code>
    /// // 收集所有驗證錯誤
    /// var errors = validations
    ///     .Select(v => v.Err())
    ///     .Where(opt => opt.IsSome)
    ///     .Select(opt => opt.Unwrap())
    ///     .ToList();
    /// </code>
    /// </example>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Option<TE> Err()
    {
        ThrowIfUninitialized();
        return IsOk ? Option<TE>.None : Option<TE>.Some(_error);
    }

    #endregion

    #region LINQ Support

    /// <summary>
    /// LINQ Select 支援，等同於 <see cref="Map{TU}"/>。
    /// </summary>
    /// <remarks>
    /// <para><b>適用情境</b></para>
    /// <para>支援 LINQ 的查詢語法 (Query Syntax)，讓代碼更具可讀性。</para>
    /// </remarks>
    /// <example>
    /// <code>
    /// var result = from user in GetUser(id)
    ///              select user.Name;
    /// </code>
    /// </example>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Result<TU, TE> Select<TU>(Func<T, TU> selector) where TU : notnull => Map(selector);

    /// <summary>
    /// LINQ SelectMany 支援，等同於 <see cref="Bind{TU}"/>。
    /// </summary>
    /// <remarks>
    /// <para><b>適用情境</b></para>
    /// <para>支援 LINQ 的多重 <c>from</c> 查詢，這在處理多個相依的 Result 時非常強大，能避免多層巢狀縮排。</para>
    /// </remarks>
    /// <example>
    /// <code>
    /// // 依序取得使用者、訂單，最後計算總額
    /// // 任一步驟失敗都會直接回傳錯誤
    /// var total = from user in GetUser(id)
    ///             from order in GetLatestOrder(user.Id)
    ///             select order.Total;
    /// </code>
    /// </example>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Result<TResult, TE> SelectMany<TU, TResult>(
        Func<T, Result<TU, TE>> selector,
        Func<T, TU, TResult> resultSelector)
        where TU : notnull
        where TResult : notnull
    {
        ThrowIfUninitialized();
        if (!IsOk)
        {
            return Result<TResult, TE>.Err(_error);
        }

        // 以單次 TryGetOk 取代「IsOk 判斷 + Unwrap()/UnwrapErr()」的組合：
        // 後者會讓同一個 intermediate 重複執行 ThrowIfUninitialized 與狀態分支共三次。
        return selector(_value).TryGetOk(out var value, out var error)
            ? Result<TResult, TE>.Ok(resultSelector(_value, value))
            : Result<TResult, TE>.Err(error);
    }

    #endregion

    #region Functional Extensions (Rust-like)

    /// <summary>
    /// 如果成功，應用映射函數；否則回傳預設值。
    /// </summary>
    /// <remarks>
    /// <para><b>適用情境</b></para>
    /// <para>當你需要將 Result 統一轉換為某個值，且失敗時有固定的預設值時使用。</para>
    /// </remarks>
    /// <example>
    /// <code>
    /// // 若成功則轉為字串，失敗則回傳 "Empty"
    /// var msg = result.MapOr("Empty", v => v.ToString());
    /// </code>
    /// </example>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public TU MapOr<TU>(TU defaultValue, Func<T, TU> mapper) where TU : notnull
    {
        ThrowIfUninitialized();
        return IsOk ? mapper(_value) : defaultValue;
    }

    /// <summary>
    /// 如果成功，應用映射函數；否則應用錯誤處理函數。
    /// </summary>
    /// <remarks>
    /// <para><b>適用情境</b></para>
    /// <para>當你需要將 Result 統一轉換為某個值，且成功與失敗的轉換邏輯不同時使用（類似 <see cref="Match{TResult}"/>）。</para>
    /// </remarks>
    /// <example>
    /// <code>
    /// // 若成功則轉為字串，失敗則回傳錯誤訊息
    /// var msg = result.MapOrElse(
    ///     err => $"Error: {err}",
    ///     val => $"Value: {val}"
    /// );
    /// </code>
    /// </example>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public TU MapOrElse<TU>(Func<TE, TU> fallback, Func<T, TU> mapper) where TU : notnull
    {
        ThrowIfUninitialized();
        return IsOk ? mapper(_value) : fallback(_error);
    }

    #endregion

    #region Deconstruct

    /// <summary>
    /// 將 <see cref="Result{T, TE}"/> 解構為元組 <c>(bool isOk, T? value, TE? error)</c>。
    /// </summary>
    /// <exception cref="InvalidOperationException">當此 Result 處於未初始化狀態時擲出。</exception>
    /// <remarks>
    /// <para><b>適用情境</b></para>
    /// <para>支援 C# 的解構語法與 Pattern Matching，特別適合在 switch 表達式中使用。</para>
    /// <para><b>為什麼本方法會對未初始化狀態拋出例外</b></para>
    /// <para>
    /// 解構是<b>讀取內部值</b>的操作，因此與 <see cref="Match{TResult}"/>、<see cref="Map{TU}"/> 同樣中毒化未初始化狀態，
    /// 而不歸屬於 <see cref="Equals(Result{T,TE})"/>／<see cref="GetHashCode"/>／<see cref="ToString"/> 那組
    /// 「依 .NET 慣例不得拋出」的成員。
    /// </para>
    /// <para>
    /// 若不拋出，下方 <c>(false, _, var e)</c> 這條在文件中被推薦的分支，會在 <typeparamref name="TE"/> 為 enum 時
    /// 拿到 <c>default(TE)</c>——通常是一個有意義的列舉成員——使呼叫端得到一個看似合法、實則憑空捏造的業務錯誤。
    /// 這與 <see cref="ToString"/> 曾輸出誤導性的 <c>"Err(None)"</c> 是同一個問題。
    /// </para>
    /// <para>
    /// 若需要在解構前安全地判斷，請使用 <see cref="IsUninitialized"/>。
    /// </para>
    /// </remarks>
    /// <example>
    /// <code>
    /// var message = result switch
    /// {
    ///     (true, var v, _) => $"Success: {v}",
    ///     (false, _, var e) => $"Error: {e}"
    /// };
    /// </code>
    /// </example>
    public void Deconstruct(out bool isOk, out T? value, out TE? error)
    {
        ThrowIfUninitialized();

        if (IsOk)
        {
            isOk = true;
            value = _value;
            error = default;
        }
        else
        {
            isOk = false;
            value = default;
            error = _error;
        }
    }

    #endregion

    #region Equality

    /// <summary>
    /// 判斷目前的 <see cref="Result{T, TE}"/> 是否與另一個 <see cref="Result{T, TE}"/> 相等。
    /// </summary>
    /// <param name="other">要比較的另一個 <see cref="Result{T, TE}"/>。</param>
    /// <returns>若兩者都是 Ok 且值相等，或都是 Err 且錯誤相等，則為 <c>true</c>；否則為 <c>false</c>。</returns>
    /// <remarks>
    /// <para><b>與 <see cref="CompareTo(Result{T,TE})"/> 行為不同的重要提醒</b></para>
    /// <para>
    /// 本方法（以及 <see cref="GetHashCode"/>、<see cref="ToString"/>、<c>==</c>/<c>!=</c> 運算子）
    /// <b>不會</b>對「未初始化」的 <see cref="Result{T,TE}"/>（即 <c>default(Result&lt;T,TE&gt;)</c>）拋出例外，
    /// 這與 <see cref="Unwrap"/>、<see cref="Map{TU}"/>、<see cref="CompareTo(Result{T,TE})"/> 等其他成員刻意「中毒化」未初始化狀態的行為不同。
    /// </para>
    /// <para>
    /// 兩個未初始化的 <see cref="Result{T,TE}"/> 會被視為彼此相等（<c>default == default</c> 為 <c>true</c>）。
    /// 這是刻意的設計：.NET 慣例要求 <see cref="object.Equals(object?)"/>、<see cref="object.GetHashCode"/>、
    /// <see cref="object.ToString"/> 不應拋出例外，以免破壞 <see cref="System.Collections.Generic.Dictionary{TKey,TValue}"/>、
    /// <see cref="System.Collections.Generic.HashSet{T}"/> 或偵錯工具（例如監看視窗）等場景。
    /// 若需要偵測未初始化狀態並主動阻擋，請使用會拋出例外的成員（如 <see cref="CompareTo(Result{T,TE})"/> 或 <see cref="Unwrap"/>）。
    /// </para>
    /// <para>
    /// 比較以 <see cref="_state"/> 為第一道判準，因此未初始化的 Result <b>不會</b>等於錯誤值恰好為
    /// <c>default(TE)</c> 的合法 Err（例如 <c>default(Result&lt;int, MyEnum&gt;)</c> 不等於 <c>Err(MyEnum.None)</c>）。
    /// </para>
    /// </remarks>
    public bool Equals(Result<T, TE> other)
    {
        if (_state != other._state)
        {
            return false;
        }

        return _state switch
        {
            ResultState.Ok => EqualityComparer<T>.Default.Equals(_value, other._value),
            ResultState.Err => EqualityComparer<TE>.Default.Equals(_error, other._error),
            _ => true // 兩者皆為未初始化
        };
    }

    /// <inheritdoc/>
    public override bool Equals(object? obj) => obj is Result<T, TE> other && Equals(other);

    /// <summary>
    /// 取得目前 <see cref="Result{T, TE}"/> 的雜湊碼。
    /// </summary>
    /// <remarks>
    /// 與 <see cref="Equals(Result{T,TE})"/> 一致，對未初始化的 <see cref="Result{T,TE}"/> 呼叫本方法不會拋出例外
    /// （避免破壞雜湊容器的內部不變性），詳見 <see cref="Equals(Result{T,TE})"/> 的備註。
    /// </remarks>
    public override int GetHashCode() => _state switch
    {
        ResultState.Ok => HashCode.Combine(ResultState.Ok, _value),
        ResultState.Err => HashCode.Combine(ResultState.Err, _error),
        _ => 0
    };

    /// <summary>
    /// 傳回目前 <see cref="Result{T, TE}"/> 的字串表示，格式為 <c>Ok(value)</c> 或 <c>Err(error)</c>。
    /// </summary>
    /// <remarks>
    /// <para>
    /// 與 <see cref="Equals(Result{T,TE})"/> 一致，對未初始化的 <see cref="Result{T,TE}"/> 呼叫本方法不會拋出例外，
    /// 而是回傳 <c>"Uninitialized"</c>。此輸出取代了先前版本的 <c>"Err()"</c>——後者在
    /// <typeparamref name="TE"/> 為 enum 時會顯示成具誤導性的 <c>"Err(None)"</c>，讓未初始化的 struct
    /// 在偵錯工具中看起來像是一個合法的失敗結果。
    /// </para>
    /// <para><b>安全性提醒</b>：本方法會將 <typeparamref name="T"/>／<typeparamref name="TE"/> 的內容直接格式化進輸出字串。
    /// 若這些型別可能承載敏感資訊（密碼、Token、個資等），請避免讓 <see cref="ToString"/> 的結果流入記錄檔（log）、
    /// 遙測系統或直接回傳給用戶端。</para>
    /// </remarks>
    public override string ToString() => _state switch
    {
        ResultState.Ok => $"Ok({_value})",
        ResultState.Err => $"Err({_error})",
        _ => "Uninitialized"
    };

    /// <summary>比較兩個 Result 是否相等。</summary>
    public static bool operator ==(Result<T, TE> left, Result<T, TE> right) => left.Equals(right);

    /// <summary>比較兩個 Result 是否不相等。</summary>
    public static bool operator !=(Result<T, TE> left, Result<T, TE> right) => !left.Equals(right);

    #endregion

    #region IComparable

    /// <summary>
    /// 比較目前的 <see cref="Result{T, TE}"/> 與另一個 <see cref="Result{T, TE}"/> 的順序。
    /// </summary>
    /// <param name="other">要比較的另一個 <see cref="Result{T, TE}"/>。</param>
    /// <returns>
    /// 小於零表示此實例小於 <paramref name="other"/>；
    /// 零表示此實例等於 <paramref name="other"/>；
    /// 大於零表示此實例大於 <paramref name="other"/>。
    /// </returns>
    /// <remarks>
    /// 排序規則：<c>Err</c> 小於 <c>Ok</c>。若兩者皆為 <c>Ok</c> 或皆為 <c>Err</c>，則比較其包含的值。
    /// </remarks>
    public int CompareTo(Result<T, TE> other)
    {
        // this 與 other 都必須初始化；ThrowIfUninitialized 是私有實例方法，
        // 但在同一型別內可對其他實例呼叫，藉此重用同一份「未初始化」判斷邏輯，避免兩處定義互相漂移。
        ThrowIfUninitialized();
        other.ThrowIfUninitialized();

        if (IsOk && other.IsOk)
        {
            return Comparer<T>.Default.Compare(_value, other._value);
        }

        if (IsErr && other.IsErr)
        {
            return Comparer<TE>.Default.Compare(_error, other._error);
        }

        // Err < Ok
        return IsOk ? 1 : -1;
    }

    /// <summary>
    /// 比較目前的實例與另一個物件的順序。
    /// </summary>
    /// <param name="obj">要比較的物件。</param>
    /// <returns>一個整數，指出此實例在排序順序中位於指定物件之前、之後或相同位置。</returns>
    /// <exception cref="ArgumentException">當 <paramref name="obj"/> 的類型不正確時擲出。</exception>
    public int CompareTo(object? obj)
    {
        if (obj is null)
        {
            return 1;
        }

        if (obj is Result<T, TE> other)
        {
            return CompareTo(other);
        }

        // 使用 typeof(...) 而非 nameof(...)：後者只會產生 "Result"，遺漏泛型參數，
        // 對呼叫端判斷「應該傳入哪個具體型別」毫無幫助。
        throw new ArgumentException($"Object must be of type {typeof(Result<T, TE>)}", nameof(obj));
    }

    /// <summary>
    /// 判斷左運算元是否小於右運算元。
    /// </summary>
    public static bool operator <(Result<T, TE> left, Result<T, TE> right) => left.CompareTo(right) < 0;

    /// <summary>
    /// 判斷左運算元是否小於或等於右運算元。
    /// </summary>
    public static bool operator <=(Result<T, TE> left, Result<T, TE> right) => left.CompareTo(right) <= 0;

    /// <summary>
    /// 判斷左運算元是否大於右運算元。
    /// </summary>
    public static bool operator >(Result<T, TE> left, Result<T, TE> right) => left.CompareTo(right) > 0;

    /// <summary>
    /// 判斷左運算元是否大於或等於右運算元。
    /// </summary>
    public static bool operator >=(Result<T, TE> left, Result<T, TE> right) => left.CompareTo(right) >= 0;

    #endregion
}
