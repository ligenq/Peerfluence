using Peerfluence.Services;

namespace Peerfluence.Tests.Services;

public class RemoteControlStatusTests
{
    [Fact]
    public void Listening_RecordsThePortAndWhoCanReachIt_AndSaysSo()
    {
        var sut = new RemoteControlStatus();
        var raised = 0;
        sut.Changed += (_, _) => raised++;

        sut.Report(RemoteControlState.Listening, 9091, reachableFromOtherMachines: true);

        Assert.Equal(RemoteControlState.Listening, sut.State);
        Assert.Equal(9091, sut.Port);
        Assert.True(sut.ReachableFromOtherMachines);
        Assert.Equal(1, raised);
    }

    /// <summary>
    /// Only a running listener can be reached at all, so nothing else may claim other machines can
    /// reach it, whatever the caller passed.
    /// </summary>
    [Theory]
    [InlineData(RemoteControlState.Off)]
    [InlineData(RemoteControlState.RefusedWithoutCredentials)]
    [InlineData(RemoteControlState.PortUnavailable)]
    public void OnlyARunningListener_IsReachableFromOtherMachines(RemoteControlState state)
    {
        var sut = new RemoteControlStatus();

        sut.Report(state, 9091, reachableFromOtherMachines: true);

        Assert.False(sut.ReachableFromOtherMachines);
    }

    [Fact]
    public void Stopping_ForgetsThePort()
    {
        var sut = new RemoteControlStatus();
        sut.Report(RemoteControlState.Listening, 9091);

        sut.Report(RemoteControlState.Off, 9091);

        Assert.Equal(0, sut.Port);
    }

    [Fact]
    public void APortThatCouldNotBeOpened_IsKept_SoTheScreenCanNameIt()
    {
        var sut = new RemoteControlStatus();

        sut.Report(RemoteControlState.PortUnavailable, 9091);

        Assert.Equal(9091, sut.Port);
    }
}
