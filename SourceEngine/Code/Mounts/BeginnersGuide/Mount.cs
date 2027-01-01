using Source1.Valve;

namespace Source1.BeginnersGuide;

public sealed class Mount : SourceGameMount
{
	// Based on Portal 2 engine branch, use LaterMapFormat
	internal override BspFormat CreateMapFormat() => new LaterMapFormat();
	// Future l10n support for mounts: this game has four language folders
	// for French, German, Russian, and Spanish.
	protected override string ContentDirectory => "beginnersguide";
	public override string Ident => "beginnersguide";
	public override string Title => "The Beginner's Guide";
	public override long AppId => 303210;
}
