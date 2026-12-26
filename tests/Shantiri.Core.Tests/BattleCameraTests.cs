using System.Numerics;
using Xunit;

namespace Shantiri.Core.Tests;

public sealed class BattleCameraTests
{
    // H5-Render: docs/pseudocode/camera.md §4: poziomo zawsze 54 stopnie, a w pionie tyle, ile wynika z kształtu ekranu.
    [Theory]
    [InlineData(1920, 1080)]
    [InlineData(1600, 1200)]
    public void Whole_screen_has_the_angle_of_the_game(double width, double height)
    {
        var vertical = BattleCamera.FindFieldOfView(height, width, height) * Math.PI / 180;
        Assert.Equal(54, Math.Atan(Math.Tan(vertical / 2) * width / height) * 360 / Math.PI, 0.01);
    }

    [Fact]
    public void Narrow_screen_keeps_the_vertical_angle_and_moves_the_camera_away()
    {
        Assert.Equal(BattleCamera.FindFieldOfView(1200, 1600, 1200), BattleCamera.FindFieldOfView(1280, 1024, 1280), 0.001f);
        Assert.Equal(42, BattleCamera.FindStart(1920, 1080));
        Assert.Equal(42 * MathF.Sqrt(1280f / 1024 * 4 / 3), BattleCamera.FindStart(1024, 1280), 0.001f);
    }

    [Fact]
    public void Part_of_the_screen_shows_the_model_in_the_same_size()
    {
        // Wysokość w pikselach to wysokość obrazu przez tangens połowy kąta.
        var whole = 1080 / Math.Tan(BattleCamera.FindFieldOfView(1080, 1920, 1080) * Math.PI / 360);
        var part = 400 / Math.Tan(BattleCamera.FindFieldOfView(400, 1920, 1080) * Math.PI / 360);
        Assert.Equal(whole, part, 0.01);
    }

    [Fact]
    public void Unit_in_the_middle_of_the_field_is_nearer_than_the_point_under_it()
    {
        // Oko jest o 42 od punktu dwa pod gruntem, a środek jednostki o jeden nad nim.
        Assert.Equal(42 - 3 * MathF.Sqrt(0.5f), BattleCamera.FindDepth(42, 1, -45), 0.001f);
        Assert.Equal(42, BattleCamera.FindDepth(42, 1, 0), 0.001f);
    }

    [Fact]
    public void Scene_camera_sees_the_field_like_the_game()
    {
        var ray = BattleCamera.CreateScene().GetRay(default, 1);

        // Oko jest o 42 od punktu dwa pod środkiem pola.
        Assert.Equal(42, Vector3.Distance(ray.Start, new(0, 0, -2)), 0.001f);
        Assert.Equal(0, Vector3.Distance(ray.GetPoint(42), new(0, 0, -2)), 0.001f);
        // Górny brzeg obrazu jest dalej w głąb pola, a prawy bardziej w prawo.
        Assert.True(BattleCamera.CreateScene().GetRay(new(0, 1), 1).Direction.Z > ray.Direction.Z);
        Assert.True(BattleCamera.CreateScene().GetRay(new(1, 0), 1).Direction.X > 0);
    }
}
