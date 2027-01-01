namespace GoldSrc;

public class RicochetMount : GameMount
{
	internal override void ConfigurePush( Maps.PushTrigger trigger ) => trigger.ScaleByTickRate = true;
	public override string Ident => "ricochet";
	public override string Title => "Ricochet";
	public override long AppId => 60;
	public override IReadOnlyList<string> GameDirs { get; } = ["ricochet_hd", "ricochet"];
}
