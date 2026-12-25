using Xunit;

namespace Shantiri.Core.Tests;

/// <summary>Projekty projektanta obiektów: zakładki, nazwy, odłożone pliki i zapis na dysku.</summary>
public sealed class MapObjectProjectTests : IDisposable
{
    private const string Sign = "AdvMapSignShared";

    private readonly TemporaryFolder _folder = new();

    public void Dispose() => _folder.Dispose();

    [Fact]
    public void Closed_project_stays_on_the_list()
    {
        var projects = new MapObjectProjects().Add("A", Sign, null).Add("B", Sign, "MapObjects/Sign.xdb").Add("C", Sign, null);
        var (a, b, c) = (projects.Items[0], projects.Items[1], projects.Items[2]);
        Assert.Equal(c.Id, projects.CurrentId);

        // Zakładka obok zajmuje miejsce zamkniętej, a zamknięcie innej nic nie przełącza.
        projects = projects.Show(b.Id).Close(b.Id);
        Assert.Equal(c.Id, projects.CurrentId);
        projects = projects.Close(a.Id);
        Assert.Equal(c.Id, projects.CurrentId);
        projects = projects.Close(c.Id);
        Assert.Null(projects.CurrentId);
        Assert.Empty(projects.Open);
        Assert.Equal(["A", "B", "C"], projects.Items.Select(project => project.Name));

        projects = projects.Show(b.Id);
        Assert.Equal([b.Id], projects.Open.Select(project => project.Id));
        Assert.Equal(["A", "C"], projects.Remove(b.Id).Items.Select(project => project.Name));
        Assert.Null(projects.Remove(b.Id).CurrentId);
        Assert.Null(projects.Show("nie ma").CurrentId);
    }

    [Fact]
    public void Two_projects_never_share_a_name()
    {
        var projects = new MapObjectProjects().Add(" Znak ", Sign, null).Add("znak", Sign, null).Add("", Sign, null);

        Assert.Equal(["Znak", "znak 2", "Nowy projekt"], projects.Items.Select(project => project.Name));
        Assert.False(projects.IsNameFree("ZNAK "));
        Assert.True(projects.IsNameFree("ZNAK", projects.Items[0].Id));
    }

    [Fact]
    public void Files_go_to_the_project_on_top()
    {
        var projects = new MapObjectProjects();
        Assert.Null(projects.Current);
        projects = projects.Add("A", Sign, null).Add("B", Sign, null);
        var (a, b) = (projects.Items[0].Id, projects.Items[1].Id);
        Assert.Equal(b, projects.Current!.Id);
        Assert.Equal(b, projects.Show(null).Current!.Id); // z ekranu startowego ostatnia zakładka
        Assert.Equal(a, projects.Show(a).Current!.Id);

        projects = projects.ToggleAsset(a, "Look/1.xdb").ToggleAsset(a, "Look/2.xdb");
        Assert.Equal(["Look/2.xdb", "Look/1.xdb"], projects.Find(a)!.Assets);
        Assert.Equal(["Look/1.xdb"], projects.ToggleAsset(a, "look/2.XDB").Find(a)!.Assets);
        Assert.Empty(projects.Find(b)!.Assets);
    }

    [Fact]
    public void Projects_come_back_after_a_restart()
    {
        var session = CreateSession();
        var projects = session.Projects.Add("Znak", Sign, null);
        var id = projects.CurrentId!;
        SavedField[] fields = [new("activeTiles", "", null, "", [new("Item", "", null, "", [new("x", "1", null, "", []), new("y", "0", null, "", [])])]), new("Model", "", "Look/1.xdb", "xpointer(/Model)", [])];
        session.Projects = projects.ToggleAsset(id, "Look/1.xdb").Update(id, project => project with { Design = new("Żółty", "Opis", fields) });

        var read = CreateSession().Projects;

        Assert.Equal(id, read.CurrentId);
        var project = Assert.Single(read.Items);
        Assert.Equal(("Znak", Sign, null, true), (project.Name, project.Type, project.Source, project.IsOpen));
        Assert.Equal(["Look/1.xdb"], project.Assets);
        Assert.Equal(("Żółty", "Opis"), (project.Design!.Name, project.Design.Description));
        Assert.Equal("1", project.Design.Fields[0].Fields[0].Fields[0].Text);
        Assert.Equal(("Look/1.xdb", "xpointer(/Model)"), (project.Design.Fields[1].Link, project.Design.Fields[1].Fragment));
    }

    [Fact]
    public void Damaged_list_of_projects_is_kept_aside()
    {
        var session = CreateSession();
        session.Projects = session.Projects.Add("Znak", Sign, null);
        var file = Directory.GetFiles(_folder.Path, "projects.json", SearchOption.AllDirectories).Single();
        File.WriteAllText(file, "{ zepsute");

        session = CreateSession();
        Assert.Empty(session.Projects.Items);
        session.Projects = session.Projects.Add("Nowy", Sign, null);

        Assert.Equal("{ zepsute", File.ReadAllText(Path.Combine(Path.GetDirectoryName(file)!, "projects.damaged.json")));
        Assert.Equal("Nowy", Assert.Single(CreateSession().Projects.Items).Name);
    }

    private CoreSession CreateSession() => new([], new SettingsStore(Path.Combine(_folder.Path, "Data")));
}
