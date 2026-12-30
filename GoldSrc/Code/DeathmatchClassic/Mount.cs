namespace GoldSrc;

public class DeathmatchClassicMount : GameMount
{
	internal override GoldSrcSurfaceProfile SurfaceProfile => GoldSrcSurfaceProfile.DeathmatchClassic;
	internal override void ConfigurePush( Maps.PushTrigger trigger )
	{
		trigger.PlayersOnly = true;
		trigger.ScaleByTickRate = true;
	}

	public override string Ident => "dmc";
	public override string Title => "Deathmatch Classic";
	public override long AppId => 40;
	public override IReadOnlyList<string> GameDirs { get; } = ["dmc_hd", "dmc"];
}
