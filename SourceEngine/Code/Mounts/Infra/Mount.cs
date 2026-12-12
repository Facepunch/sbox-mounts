using Source1.Valve;

namespace Source1.Infra;

public sealed class Mount : ValveGameMount
{
	public override long AppId => 251110;
	public override string Ident => "infra";
	public override string Title => "INFRA";
	protected override string ContentDirectory => "infra";
	internal override BspFormat CreateMapFormat() => new InfraMapFormat();
}

internal sealed class InfraMapFormat : LaterMapFormat
{
	internal override int MaxVersion => 22;
	internal override int DispInfoStride(int version) => 176;
}
