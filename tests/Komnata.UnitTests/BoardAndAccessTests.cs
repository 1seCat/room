using Komnata.Domain;
using Xunit;

namespace Komnata.UnitTests;

public sealed class BoardGeometryTests
{
    [Theory]
    [InlineData(0, 0, true)]
    [InlineData(-100_000, 100_000, true)]
    [InlineData(100_001, 0, false)]
    [InlineData(-100_000.5, 0, false)]
    [InlineData(double.NaN, 0, false)]
    [InlineData(double.PositiveInfinity, 0, false)]
    public void IsValidPosition_RejectsOutOfRangeAndNonFiniteValues(double x, double y, bool expected)
    {
        Assert.Equal(expected, BoardGeometry.IsValidPosition(x, y));
    }

    [Theory]
    [InlineData(80, 60, true)]
    [InlineData(2000, 2000, true)]
    [InlineData(500, 500, true)]
    [InlineData(79.9, 100, false)]
    [InlineData(100, 59.9, false)]
    [InlineData(2000.1, 100, false)]
    [InlineData(100, double.NaN, false)]
    public void IsValidSize_EnforcesMinAndMax(double width, double height, bool expected)
    {
        Assert.Equal(expected, BoardGeometry.IsValidSize(width, height));
    }

    [Theory]
    [InlineData(12.34, 12.3)]
    [InlineData(12.35, 12.4)]
    [InlineData(-0.04, 0.0)]
    public void Round_RoundsToOneDecimal(double value, double expected)
    {
        Assert.Equal(expected, BoardGeometry.Round(value));
    }
}

public sealed class RoomAccessTests
{
    private static readonly Guid RoomA = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid RoomB = Guid.Parse("22222222-2222-2222-2222-222222222222");

    [Fact]
    public void CanViewUserData_AllowsOwnerAndMembersOfSameRoom()
    {
        Assert.True(RoomAccess.CanViewUserData(isSelf: true, viewerRoomId: null, targetRoomId: RoomA));
        Assert.True(RoomAccess.CanViewUserData(isSelf: false, viewerRoomId: RoomA, targetRoomId: RoomA));
    }

    [Fact]
    public void CanViewUserData_DeniesOtherRoomsAndUsersWithoutRoom()
    {
        Assert.False(RoomAccess.CanViewUserData(isSelf: false, viewerRoomId: RoomA, targetRoomId: RoomB));
        Assert.False(RoomAccess.CanViewUserData(isSelf: false, viewerRoomId: null, targetRoomId: RoomA));
        Assert.False(RoomAccess.CanViewUserData(isSelf: false, viewerRoomId: RoomA, targetRoomId: null));
    }

    [Fact]
    public void CanLeaveRoom_IsForbiddenForOwner()
    {
        Assert.True(RoomAccess.CanLeaveRoom(RoomRole.Member));
        Assert.False(RoomAccess.CanLeaveRoom(RoomRole.Owner));
    }
}

public sealed class StorageQuotaTests
{
    [Theory]
    [InlineData(100, 50, 200, true)]
    [InlineData(150, 50, 200, true)]
    [InlineData(151, 50, 200, false)]
    [InlineData(0, 201, 200, false)]
    [InlineData(200, 0, 200, true)]
    public void HasRoomFor_RespectsLimit(long used, long additional, long limit, bool expected)
    {
        Assert.Equal(expected, StorageQuota.HasRoomFor(used, additional, limit));
    }

    [Fact]
    public void Remaining_NeverGoesNegative()
    {
        Assert.Equal(50, StorageQuota.Remaining(150, 200));
        Assert.Equal(0, StorageQuota.Remaining(250, 200));
    }

    [Fact]
    public void DefaultLimit_IsTwoGigabytes()
    {
        Assert.Equal(2L * 1024 * 1024 * 1024, Limits.MaxUserStorageBytes);
        Assert.Equal(10L * 1024 * 1024, Limits.MaxFileSizeBytes);
    }
}
