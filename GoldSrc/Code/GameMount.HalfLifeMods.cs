namespace GoldSrc;

/// <summary>GoldSrc mods whose content is installed beside Half-Life's valve directory.</summary>
public abstract class HalfLifeModMount : GameMount
{
	public override long AppId => 70;
	public override IReadOnlyList<string> GameDirs => [Ident, "valve"];

	protected override void Initialize( InitializeContext context )
	{
		base.Initialize( context );
		IsInstalled = FileSystem?.DirectoryExists( Ident ) == true;
	}
}

public sealed class ScientistSlaughterhouseMount : HalfLifeModMount
{
	public override string Ident => "ssh";
	public override string Title => "Scientist Slaughterhouse";

	internal override bool IsLoopingSound( string path ) => path == "sound/ambience/screammachine.wav";
}
