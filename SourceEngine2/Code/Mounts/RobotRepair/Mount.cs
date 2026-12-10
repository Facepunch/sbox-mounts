using SourceEngine2;

namespace RobotRepair;

public sealed class Mount : GameMount
{
	public override string Ident => "robotrepair";
	public override string Title => "The Lab - Robot Repair";
	public override long? SteamAppId => 450390;
	protected override string ContentPath => "RobotRepair/vr/pak01_dir.vpk";
	protected override string[] DependencyArchives => ["RobotRepair/portal2_imported/pak01_dir.vpk", "RobotRepair/core/pak01_dir.vpk"];
}
