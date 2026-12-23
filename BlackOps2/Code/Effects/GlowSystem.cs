namespace BlackOps2;

/// <summary>Lets the finishes of upgraded guns flicker.</summary>
public sealed class GlowSystem : GameObjectSystem<GlowSystem>
{
	public GlowSystem( Scene scene ) : base( scene ) => Listen( Stage.FinishUpdate, 10, Update, "Black Ops II finishes" );

	static void Update() => (Sandbox.Mounting.Directory.Get( GameMount.Id ) as GameMount)?.Materials?.Flicker( Time.Now );
}
