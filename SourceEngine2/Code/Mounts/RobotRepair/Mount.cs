using SourceEngine2;

namespace RobotRepair;

public sealed class Mount : VrMount
{
	public override string Ident => "robotrepair";
	public override string Title => "The Lab - Robot Repair";
	public override long? SteamAppId => 450390;
	protected override string ContentPath => "RobotRepair/vr/pak01_dir.vpk";
	protected override string[] DependencyArchives => ["RobotRepair/portal2_imported/pak01_dir.vpk", "RobotRepair/core/pak01_dir.vpk"];

	protected override string FindMaterial( string modelPath, string path )
		=> base.FindMaterial( modelPath, path ) ?? (path == "materials/chell_hair.vmat"
			? FindDependency( "materials/models/player/chell/chell_hair.vmat" ) : null);
}
