using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using Fixes.Models;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using SwiftlyS2.Shared;
using SwiftlyS2.Shared.Memory;

namespace Fixes.Services.AbstractEntityFix;

internal class AbstractEntityFixService : IDisposable
{
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate byte ConstructEntityDelegate(nint entitySystem, nint identity, nint subclassName);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate byte CanConstructDelegate(nint entityClass);

    private const int IdentityClassOffset = 0x8; // CEntityIdentity::m_pClass
    private const int ClassDesignerNameOffset = 0x68; // CEntityClass::m_designerName

    private readonly ISwiftlyCore _core;
    private readonly IDisposable? _configChangeSubscription;
    private readonly ConcurrentDictionary<nint, byte> _reportedClasses = new();
    private IUnmanagedFunction<ConstructEntityDelegate>? _constructEntity;
    private IUnmanagedFunction<CanConstructDelegate>? _canConstruct;
    private Guid? _hookId;

    public AbstractEntityFixService(ISwiftlyCore core, IOptionsMonitor<Configuration> config)
    {
        _core = core;
        SetEnabled(config.CurrentValue.EnableAbstractEntityFix);
        _configChangeSubscription = config.OnChange(cfg => _core.Scheduler.NextTick(() => SetEnabled(cfg.EnableAbstractEntityFix)));
    }

    public void Dispose()
    {
        _configChangeSubscription?.Dispose();
        SetEnabled(false);
    }

    private void SetEnabled(bool enabled)
    {
        var isEnabled = _hookId.HasValue;
        if (enabled == isEnabled)
        {
            return;
        }

        if (enabled)
        {
            EnableAbstractEntityFix();
            return;
        }

        _constructEntity!.RemoveHook(_hookId!.Value);
        _hookId = null;
        _reportedClasses.Clear();
    }

    private void EnableAbstractEntityFix()
    {
        try
        {
            if (!_core.GameData.TryGetSignature("CEntitySystem::ConstructEntity", out var constructEntityAddress)
                || !_core.GameData.TryGetSignature("CEntityClass::CanConstruct", out var canConstructAddress)
                || constructEntityAddress == 0 || canConstructAddress == 0)
            {
                throw new InvalidOperationException("Abstract entity gamedata is missing or invalid.");
            }

            _canConstruct = _core.Memory.GetUnmanagedFunctionByAddress<CanConstructDelegate>(canConstructAddress);
            _constructEntity = _core.Memory.GetUnmanagedFunctionByAddress<ConstructEntityDelegate>(constructEntityAddress);

            // On false the game releases the identity and creates no entity, as for an unknown classname.
            var hookId = _constructEntity.AddHook(next => (entitySystem, identity, subclassName) =>
                IsConstructible(identity) ? next()(entitySystem, identity, subclassName) : (byte)0);
            if (hookId == Guid.Empty)
            {
                throw new InvalidOperationException("Could not hook entity construction.");
            }
            _hookId = hookId;
        }
        catch (Exception ex)
        {
            _core.Logger.LogError(ex, "Abstract entity fix unavailable. Check the Fixes plugin gamedata; maps with abstract entities may crash the server.");
        }
    }

    private unsafe bool IsConstructible(nint identity)
    {
        var entityClass = *(nint*)(identity + IdentityClassOffset);
        if (_canConstruct!.Call(entityClass) != 0)
        {
            return true;
        }

        if (_reportedClasses.TryAdd(entityClass, 0))
        {
            // CEntityIdentity::m_designerName is still empty here: ConstructEntity copies it from the class.
            var classname = Marshal.PtrToStringUTF8(*(nint*)(entityClass + ClassDesignerNameOffset));
            _core.Scheduler.NextTick(() => _core.Logger.LogWarning("Refused to create '{Classname}': its class is abstract and would crash the server (logged once).", classname));
        }
        return false;
    }
}
