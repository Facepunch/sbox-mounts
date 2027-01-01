namespace GoldSrc;

public partial class CryOfFearMount : GameMount
{
	internal override bool IsPlayerStart( string name ) => name is "cof_coop_spawn1" or "cof_coop_spawn2" or "cof_coop_spawn3" or "cof_coop_spawn4";
	internal override bool KeepUnhandledEntities => true;
	public override string Ident => "cof";
	public override string Title => "Cry of Fear";
	public override long AppId => 223710;
	public override IReadOnlyList<string> GameDirs { get; } = ["cryoffear"];
}
