using System.Diagnostics.CodeAnalysis;
using System.Reflection;

namespace AvaloniaRouter;

internal sealed record RouteProp(PropertyInfo Property, Func<RouteContext, object?> Value);

/// <summary>每个页面层共享的参数计划。创建时登记模型，提交前计算全部变更，失败时按写入逆序恢复。</summary>
internal sealed class RouteBindings {
    private readonly List<(object Model, PropertyInfo Property, string Name, bool Query, object? Initial)> _bindings = [];
    private readonly List<object> _models = [];
    private readonly List<(object Model, RouteProp Mapping)> _props = [];
    internal IEnumerable<object> Models => _models;

    /// <summary>分别记录每个模型的绑定目标，允许主模型和多个子模型使用同名参数。</summary>
    /// <param name="instance">由页面工厂或服务作用域提供的模型实例。</param>
    /// <param name="model">注册时声明的类型，用于获取带特性的属性。</param>
    /// <param name="props">显式属性映射，优先于同属性上的绑定特性。</param>
    internal void BindModel(object instance,
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties)] Type model, IReadOnlyList<RouteProp>? props = null) {
        if (_models.Any(existing => ReferenceEquals(existing, instance))) return;
        _models.Add(instance);
        if (props != null)
            foreach (var mapping in props) _props.Add((instance, mapping));
        // 只读取已显式保留的公开属性，不扫描程序集，也不在运行时编译表达式。
        foreach (var property in model.GetProperties(BindingFlags.Instance | BindingFlags.Public)) {
            if (props?.Any(mapping => mapping.Property == property) == true) continue;
            var param = property.GetCustomAttribute<RouteParamAttribute>();
            var query = property.GetCustomAttribute<RouteQueryAttribute>();
            if (param == null && query == null) continue;
            if (param != null && query != null)
                throw new InvalidOperationException(RouterMessages.Format(RouterMessage.ConflictingBinding, property.Name));
            if (property.SetMethod?.IsPublic != true || property.GetMethod?.IsPublic != true || property.GetIndexParameters().Length != 0)
                throw new InvalidOperationException(RouterMessages.Format(RouterMessage.InvalidBinding, property.Name));
            _bindings.Add((instance, property, param?.Name ?? query?.Name ?? property.Name, query != null,
                property.GetValue(instance)));
        }
    }

    /// <summary>缺少可选参数时恢复构造后的默认值，避免复用页面残留上一次的数据。</summary>
    /// <param name="route">待提交的目标路由快照。</param>
    internal IEnumerable<ParameterChange> PrepareBindings(RouteContext route) {
        foreach (var b in _bindings) {
            var value = b.Initial;
            if (route.ReadInput(b.Name, b.Query, b.Property.PropertyType) is { } raw) {
                try {
                    value = route.Binding.ConvertTo(raw, b.Property.PropertyType);
                }
                catch (Exception error) when (route.Binding.UseInitialValueOnConversionError &&
                                               RouteBindingOptions.IsConversionError(error)) {
                    // 只容忍输入转换错误，避免复用页面时残留上次导航的值。
                    value = b.Initial;
                }
            }
            yield return new(b.Model, b.Property, b.Property.GetValue(b.Model), value);
        }
        foreach (var (model, mapping) in _props)
            yield return new(model, mapping.Property, mapping.Property.GetValue(model), mapping.Value(route));
    }

    internal readonly record struct ParameterChange(object Model, PropertyInfo Property, object? OldValue, object? NewValue);

    /// <summary>先转换所有参数再写入。属性校验抛出异常时按相反顺序恢复已修改的属性。</summary>
    /// <param name="bindings">所有匹配层的属性变更及旧值。</param>
    /// <param name="commitHistory">所有赋值成功后提交历史。提交失败时执行相同的回滚。</param>
    /// <param name="reportError">单个属性回滚失败时报告异常，并继续恢复其余属性。</param>
    internal static void ApplyParameters(ParameterChange[] bindings, Action commitHistory, Action<Exception> reportError) {
        int index = 0;
        try {
            foreach (var change in bindings) {
                index++;
                change.Property.SetValue(change.Model, change.NewValue);
            }
            // 自定义历史提交失败时也要回滚模型，缓存尚未取出。
            commitHistory();
        }
        catch {
            while (index > 0) {
                var change = bindings[--index];
                try { change.Property.SetValue(change.Model, change.OldValue); }
                catch (Exception error) { reportError(error); }
            }
            throw;
        }
    }
}
