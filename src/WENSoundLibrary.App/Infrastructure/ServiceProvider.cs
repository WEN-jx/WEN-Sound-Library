namespace WENSoundLibrary.App.Infrastructure;

/// <summary>
/// 极简 DI 容器：单例工厂 + 解析。无第三方依赖（施工单允许二选一，选择手写）。
/// </summary>
public sealed class ServiceProvider : IDisposable
{
    private readonly Dictionary<Type, Func<ServiceProvider, object>> _factories = new();
    private readonly Dictionary<Type, object> _instances = new();
    private readonly List<IDisposable> _owned = new();
    private bool _disposed;

    public void Register<TService>(Func<ServiceProvider, TService> factory) where TService : class
        => _factories[typeof(TService)] = sp => factory(sp);

    public void RegisterInstance<TService>(TService instance) where TService : class
    {
        ArgumentNullException.ThrowIfNull(instance);
        _instances[typeof(TService)] = instance;
        if (instance is IDisposable disposable)
        {
            _owned.Add(disposable);
        }
    }

    public TService Resolve<TService>() where TService : class
    {
        var type = typeof(TService);
        if (_instances.TryGetValue(type, out var existing))
        {
            return (TService)existing;
        }

        if (!_factories.TryGetValue(type, out var factory))
        {
            throw new InvalidOperationException($"服务未注册：{type.FullName}");
        }

        var created = factory(this);
        _instances[type] = created;
        return (TService)created;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        foreach (var disposable in _owned)
        {
            try { disposable.Dispose(); }
            catch { /* 关闭阶段失败不阻断退出 */ }
        }

        _owned.Clear();
        GC.SuppressFinalize(this);
    }
}
