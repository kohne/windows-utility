using HibernateSwitch.Core;

namespace HibernateSwitch.Tests;

public class StatusTests
{
    [Theory]
    [InlineData(true, true, HiberFileType.Full, HibernateState.On, true, true)]
    [InlineData(true, true, HiberFileType.None, HibernateState.On, true, true)]
    [InlineData(true, true, HiberFileType.Reduced, HibernateState.OnFastStartupOnly, true, true)]
    [InlineData(false, true, HiberFileType.Reduced, HibernateState.OnFastStartupOnly, true, true)]
    [InlineData(false, true, HiberFileType.Full, HibernateState.OnButUnavailable, true, true)]
    [InlineData(true, false, HiberFileType.Full, HibernateState.Off, false, true)]
    [InlineData(false, false, HiberFileType.None, HibernateState.Unsupported, false, false)]
    public void 無効と非対応を区別する(bool s4, bool file, HiberFileType type, HibernateState state, bool isOn, bool canToggle)
    {
        var status = HibernateStatus.From(Probe.Of(new PowerCapabilities
        {
            SystemS4 = s4, HiberFilePresent = file, HiberFileType = type,
        }));
        Assert.Equal((state, isOn, canToggle), (status.State, status.IsOn, status.CanToggle));
    }

    [Fact]
    public void 読めなければ確認できない扱いで操作させない()
    {
        var status = HibernateStatus.From(Probe<PowerCapabilities>.Fail("x"));
        Assert.Equal((HibernateState.Unknown, false, false), (status.State, status.IsOn, status.CanToggle));
    }
}
