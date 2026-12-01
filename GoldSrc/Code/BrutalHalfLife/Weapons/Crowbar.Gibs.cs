using System;
using GoldSrc.HalfLife;
using BloodColor = GoldSrc.HalfLife.Npc.BloodColor;
using Gib = GoldSrc.HalfLife.Gib;

namespace GoldSrc.BrutalHalfLife;

public sealed partial class Crowbar
{
	const string HumanGibs = BrutalHalfLifeMount.HumanGibModel;
	const string AlienGibs = "mount://bhl/bhl_v3/models/agibs1.mdl.vmdl";
	const string GibGroup = "parts";
	// Indexed by the crowbar viewmodel's gib bodygroup, starting after its empty choice.
	static readonly int[] HumanParts = [5, 1, 3, 0, 7, 16, 17, 18, 20, 26, 27, 28];
	static readonly int[] AlienParts = [0, 1, 4, 10, 13, 19];
	static readonly Vector3 HullExtent = new( 16, 16, 18 );

	[Sync( SyncFlags.FromHost ), Change( nameof( AttachedGibChanged ) )]
	public int AttachedGib { get; private set; }

	void AttachedGibChanged( int previous, int current ) => ShowAttachedGib();

	void ShowAttachedGib() =>
		ViewModel?.GetComponent<SkinnedModelRenderer>()?.SetBodyGroup( "gibs", AttachedGib );

	static int AttachmentChoice( Gib gib )
	{
		var renderer = gib.GetComponent<ModelRenderer>();
		if ( !renderer.IsValid() ) return 0;
		var variant = renderer.GetBodyGroup( GibGroup );
		if ( renderer.Model?.ResourcePath == HumanGibs ) return Array.IndexOf( HumanParts, variant ) + 1;
		if ( renderer.Model?.ResourcePath != AlienGibs ) return 0;
		var alien = Array.IndexOf( AlienParts, variant );
		return alien < 0 ? 0 : HumanParts.Length + alien + 1;
	}

	Gib FindGib( Ray ray, float reach, in SceneTraceResult solid, bool usedHull )
	{
		var nearest = solid.Hit ? MathF.Min( reach, solid.Distance ) : reach;
		Gib target = null;
		foreach ( var gib in Scene.GetAllComponents<Gib>() )
		{
			if ( gib.ScatterKey == 0 || AttachmentChoice( gib ) == 0 ) continue;
			if ( gib.GetComponent<HullCollider>() is not { } collider ) continue;
			var worldBounds = collider.GetWorldBounds();
			var bounds = worldBounds;
			if ( usedHull ) bounds = new BBox( bounds.Mins - HullExtent, bounds.Maxs + HullExtent );
			var distance = 0f;
			if ( !bounds.Contains( ray.Position ) && !bounds.Trace( ray, nearest, out distance ) ) continue;
			if ( distance >= nearest ) continue;
			// Gib hulls ignore standard traces. Check visible contact separately before accepting a swept hit.
			var offset = worldBounds.Center - ray.Position;
			if ( offset.LengthSquared > 0 && TraceLineOfFire( new Ray( ray.Position, offset.Normal ), offset.Length, 0 ).Run().Hit ) continue;
			nearest = distance;
			target = gib;
		}

		return target;
	}

	[Rpc.Host( NetFlags.OwnerOnly )]
	void ResolveGibSwing( bool heavy )
	{
		if ( !IsActive || !Owner.IsValid() ) return;
		var ray = AimRay;
		var reach = heavy ? 67 : Ballistics.Range;
		var hit = TraceMelee( ray, reach, out var usedHull );
		var gib = FindGib( ray, reach, hit, usedHull );
		if ( AttachedGib == 0 )
		{
			if ( !gib.IsValid() || (!heavy && Game.Random.Int( 0, 100 ) >= 50) ) return;
			AttachedGib = AttachmentChoice( gib );
			ConsumeGib( gib.ScatterKey );
			return;
		}

		var contact = gib.IsValid() || hit.Hit;
		var releaseChance = heavy ? (contact ? 60 : 101) : (contact ? 20 : 50);
		if ( Game.Random.Int( 0, 100 ) >= releaseChance ) return;

		var human = AttachedGib <= HumanParts.Length;
		var blood = human ? BloodColor.Red : BloodColor.Yellow;
		if ( contact )
		{
			var point = gib.IsValid() ? gib.WorldPosition : hit.HitPosition;
			ContentMount?.NpcAudio.Emit( "common/gibsplat.wav", point, pitch: Game.Random.Float( 0.85f, 1.15f ) );
			BloodEffects.Spray( blood, point, 60, "bhl" );
			if ( !gib.IsValid() ) BloodEffects.Decal( blood, point, hit.Normal, Game.Random.Int( 1, 6 ), "bhl" );
		}
		else
		{
			var part = human ? HumanParts[AttachedGib - 1] : AlienParts[AttachedGib - HumanParts.Length - 1];
			var position = ray.Position + ray.Forward * 16;
			var velocity = Owner.Velocity + ray.Forward * (heavy ? 350 : 250) + Vector3.Up * 100;
			TossGib( human, part, position, velocity, Game.Random.NextInt64( 1, long.MaxValue ) );
		}

		AttachedGib = 0;
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void ConsumeGib( long key ) =>
		Scene.GetAllComponents<Gib>().FirstOrDefault( gib => gib.ScatterKey == key )?.Consume();

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void TossGib( bool human, int part, Vector3 position, Vector3 velocity, long key )
	{
		if ( Model.Load( human ? HumanGibs : AlienGibs ) is not { IsError: false } model ) return;
		var blood = human ? BloodColor.Red : BloodColor.Yellow;
		Gib.SpawnTracked( model, GibGroup, part, position, velocity, blood, key, bloodMount: ContentMount );
	}
}
