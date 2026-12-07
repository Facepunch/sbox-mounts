namespace GoldSrc;

/// <summary>GoldSrc mods whose content is installed beside Half-Life's valve directory.</summary>
public abstract class HalfLifeModMount : HalfLifeMount
{
	internal override int GrenadeAmmoCapacity => 999;
	public override long AppId => 70;
	protected virtual string ModDirectory => Ident;
	public override IReadOnlyList<string> GameDirs => [ModDirectory, "valve"];

	protected override void Initialize( InitializeContext context )
	{
		base.Initialize( context );
		IsInstalled = FileSystem?.DirectoryExists( ModDirectory ) == true;
	}
}

public sealed class CrackLifeAnniversaryMount : HalfLifeModMount
{
	public override string Ident => "clanniversary";
	public override string Title => "Crack-Life: Anniversary";
	protected override string ModDirectory => "CLAnniversary";
}
