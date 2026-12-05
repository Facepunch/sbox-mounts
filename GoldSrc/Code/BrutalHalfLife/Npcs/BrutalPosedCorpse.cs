using GoldSrc.HalfLife;

namespace GoldSrc.BrutalHalfLife;

[Hide]
public abstract class BrutalPosedCorpse : PosedCorpse
{
	static readonly string[] LimbGroups = ["leftarm", "rightarm", "leftleg", "rightleg"];

	// Keep the chosen appearance when the same corpse is created by another peer.
	protected System.Random AppearanceRandom() => new( GameObject.Id.GetHashCode() );

	protected void SetWounds( System.Random random )
	{
		Renderer.SetBodyGroup( "torso", random.Next( 100 ) < 30 ? random.Next( 3 ) : 0 );
		foreach ( var group in LimbGroups )
			Renderer.SetBodyGroup( group, random.Next( 100 ) < 30 ? random.Next( 4 ) : 0 );
	}

	// GoldSrc settles a posed body with a point hull before using its studio hitboxes.
	internal override SceneTrace TraceMovement( Vector3 from, Vector3 to ) => Scene.Trace.Ray( from, to );
}
