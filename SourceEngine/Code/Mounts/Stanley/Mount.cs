using Source1.Valve;

namespace Source1.Stanley;

public sealed class Mount : SourceGameMount
{
	// Based on Portal 2 engine branch, use LaterMapFormat
	internal override BspFormat CreateMapFormat() => new LaterMapFormat();
	protected override string ContentDirectory => "thestanleyparable";
	public override string Ident => "stanley";
	public override string Title => "The Stanley Parable";
	public override long AppId => 221910;
}

/// <summary>
/// The mount for The Stanley Parable Demo, which contains exclusive content
/// that is not included in the full game.
/// </summary>
public sealed class DemoMount : SourceGameMount
{
	// Based on Portal 2 engine branch, use LaterMapFormat
	internal override BspFormat CreateMapFormat() => new LaterMapFormat();
	protected override string ContentDirectory => "thestanleyparabledemo";
	public override string Ident => "stanleydemo";
	public override string Title => "The Stanley Parable Demo";
	public override long AppId => 247750;
}
