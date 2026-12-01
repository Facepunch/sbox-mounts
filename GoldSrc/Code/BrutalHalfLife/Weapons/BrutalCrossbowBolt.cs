using GoldSrc.HalfLife;
using Gib = GoldSrc.HalfLife.Gib;

namespace GoldSrc.BrutalHalfLife;

[Hide]
public sealed class BrutalCrossbowBolt : CrossbowBolt
{
	internal override bool TryContactAlongPath( Vector3 end )
	{
		var start = WorldPosition;
		var travel = end - start;
		var nearest = travel.Length;
		if ( nearest <= 0 ) return false;

		var ray = new Ray( start, travel / nearest );
		Gib target = null;
		// Gib colliders ignore weapon traces. Check the authored human model along the part of the ray clear of solids.
		foreach ( var gib in Scene.GetAllComponents<Gib>() )
		{
			if ( gib.ScatterKey == 0 ||
				gib.GetComponent<ModelRenderer>()?.Model?.ResourcePath != BrutalHalfLifeMount.HumanGibModel ||
				gib.GetComponent<HullCollider>() is not { } collider ) continue;

			var bounds = collider.GetWorldBounds();
			var distance = 0f;
			if ( !bounds.Contains( start ) && !bounds.Trace( ray, nearest, out distance ) ) continue;
			if ( distance >= nearest ) continue;
			nearest = distance;
			target = gib;
		}

		if ( !target.IsValid() ) return false;
		WorldPosition = start + ray.Forward * nearest;
		Velocity = Vector3.Zero;
		if ( Game.Random.Int( 0, 1 ) == 0 ) ShowEmbeddedBolt( target.ScatterKey );
		ImpactEffects( WorldPosition, ray.Forward, true, false, ImpactMount );
		if ( !TryScheduleDetonation() ) GameObject.Destroy();
		return true;
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void ShowEmbeddedBolt( long key )
	{
		var gib = Scene.GetAllComponents<Gib>().FirstOrDefault( candidate => candidate.ScatterKey == key );
		gib?.GetComponent<ModelRenderer>()?.SetBodyGroup( "bolt", 1 );
	}
}
