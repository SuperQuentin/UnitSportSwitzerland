using System.Numerics;
using UnitSport.Concert;
using Xunit;

namespace UnitSport.Tests;

public class CameraSightTests
{
    private static readonly CameraSight.Ball[] Head = { new(new Vector3(0, 0, 1), 0.35f) };

    [Fact]
    public void AHeadAMetreInFrontOfTheLensHidesTheSubject()
    {
        Assert.True(CameraSight.Hides(Vector3.Zero, new Vector3(0, 0, 31), Head));
        Assert.True(CameraSight.Fills(Vector3.Zero, Vector3.UnitZ, 2.4f, Head));
    }

    [Fact]
    public void WhatIsBesidePastOrClippedDoesNot()
    {
        Assert.False(CameraSight.Hides(Vector3.Zero, new Vector3(31, 0, 0), Head));
        Assert.False(CameraSight.Hides(Vector3.Zero, new Vector3(0, 0, 0.9f), Head));
        Assert.False(CameraSight.Hides(new Vector3(0, 0, 0.8f), new Vector3(0, 0, 31), Head));
        // small in a wide picture
        Assert.False(CameraSight.Fills(new Vector3(0, 0, -9), Vector3.UnitZ, 60f, Head));
    }
}
