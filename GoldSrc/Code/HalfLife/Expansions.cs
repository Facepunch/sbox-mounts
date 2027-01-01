namespace GoldSrc;

public abstract class HalfLifeExpansionMount : HalfLifeGameMount
{
	internal override string PushableSlideSample => HalfLifeMount.PushboxSample;
	internal override IReadOnlyList<string> CdTracks => HalfLifeMount.Soundtrack;
	internal override IReadOnlyList<string> SpeakerPresets => HalfLifeMount.ChapterAnnouncements;
}

public class OpposingForceMount : HalfLifeExpansionMount
{
	internal override bool IsPlayerStart( string name ) => name == "info_ctfspawn";
	public override string Ident => "opfor";
	public override string Title => "Half-Life: Opposing Force";
	public override long AppId => 50;
	public override IReadOnlyList<string> GameDirs { get; } = ["gearbox_hd", "gearbox"];
}

public class BlueShiftMount : HalfLifeExpansionMount
{
	public override string Ident => "bshift";
	public override string Title => "Half-Life: Blue Shift";
	public override long AppId => 130;
	public override IReadOnlyList<string> GameDirs { get; } = ["bshift_hd", "bshift"];
}
