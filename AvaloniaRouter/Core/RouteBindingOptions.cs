using System.Globalization;

namespace AvaloniaRouter;

/// <summary>单个路由器的路径和查询转换规则。创建路由器时复制，避免不同窗口互相修改。</summary>
public sealed class RouteBindingOptions {
    private readonly Dictionary<Type, Func<object, object?>> _converters = [];

    /// <summary>转换失败时使用登记属性时的初始值。默认严格报错，setter 和 Props 错误始终终止提交。</summary>
    public bool UseInitialValueOnConversionError { get; init; }

    /// <summary>注册标量和对应数组的解析方法。非法输入应抛出 FormatException 等转换异常。</summary>
    /// <typeparam name="T">解析后的标量类型，使用非可空值类型也能处理其可空属性。</typeparam>
    /// <param name="parse">接收已解码字符串的转换委托，重复键会逐项调用。</param>
    public RouteBindingOptions AddConverter<T>(Func<string, T> parse) {
        ArgumentNullException.ThrowIfNull(parse);
        // 直接实例化 T[] 的转换路径，Native AOT 无需按运行时类型生成代码。
        _converters[typeof(T)] = value => parse((string)value);
        _converters[typeof(T[])] = values => ((string[])values).Select(parse).ToArray();
        return this;
    }

    internal RouteBindingOptions Copy() {
        var copy = new RouteBindingOptions { UseInitialValueOnConversionError = UseInitialValueOnConversionError };
        foreach (var pair in _converters) copy._converters.Add(pair.Key, pair.Value);
        return copy;
    }

    private static readonly RouteBindingOptions BuiltIn = new RouteBindingOptions()
        .AddConverter<int>(text => int.Parse(text, CultureInfo.InvariantCulture))
        .AddConverter<long>(text => long.Parse(text, CultureInfo.InvariantCulture))
        .AddConverter<Guid>(Guid.Parse)
        .AddConverter<DateOnly>(text => DateOnly.Parse(text, CultureInfo.InvariantCulture))
        .AddConverter<TimeOnly>(text => TimeOnly.Parse(text, CultureInfo.InvariantCulture))
        .AddConverter<TimeSpan>(text => TimeSpan.Parse(text, CultureInfo.InvariantCulture))
        .AddConverter<decimal>(text => decimal.Parse(text, CultureInfo.InvariantCulture))
        .AddConverter<Uri>(text => new Uri(text, UriKind.RelativeOrAbsolute));

    /// <summary>仅处理输入类型或格式错误，用户代码中的其他异常仍需报告。</summary>
    internal static bool IsConversionError(Exception error) =>
        error is ArgumentException or FormatException or OverflowException or InvalidCastException;

    /// <param name="value">已解码的单值、多值或元数据。</param>
    /// <param name="type">目标属性或手动读取指定的类型。</param>
    internal object? ConvertTo(object value, Type type) {
        type = Nullable.GetUnderlyingType(type) ?? type;
        if (value is string && !type.IsArray || value is string[] && type.IsArray) {
            if (_converters.TryGetValue(type, out var custom)) return custom(value);
            if (BuiltIn._converters.TryGetValue(type, out var parse)) return parse(value);
        }
        if (type.IsInstanceOfType(value)) return value;
        if (type.IsEnum) return Enum.Parse(type, value.ToString()!, true);
        return Convert.ChangeType(value, type, CultureInfo.InvariantCulture);
    }
}
