using Sandbox;
using System;

namespace ShadowsOfTheEmpire;

// One class-zero Blst bank per encounter. The source actor may despawn in flight.
public sealed class HothBlasters : Component
{
	internal SpeederAssets Source { get; private set; }
	public Model Beam { get; private set; }
	public int Capacity { get; private set; }
	int users, active;

	internal void Acquire( SpeederAssets source )
	{
		Source = source;
		Beam = source.Beam;
		Capacity = source.Capacity;
		users++;
	}

	internal void Release()
	{
		users--;
		if ( users == 0 && active == 0 ) GameObject.Destroy();
	}
	struct Blast
	{
		internal GameObject Object, Owner;
		internal float Life, Damage, WorldDamage;
		internal Vector3 Direction;
	}
	Blast[] pool;
	int next;

	internal void Fire( GameObject owner, Vector3 start, Rotation rotation, float life, float damage, float worldDamage = 0 )
	{
		pool ??= new Blast[Capacity];
		ref var shot = ref pool[next];
		next = (next + 1) % pool.Length;
		if ( shot.Life <= 0 ) active++;
		if ( !shot.Object.IsValid() )
		{
			shot.Object = new GameObject( false, "Hoth bolt" ) { Parent = GameObject };
			shot.Object.AddComponent<ModelRenderer>().Model = Beam;
			shot.Object.WorldScale = new Vector3( 1, 60, 1 );
		}
		shot.Owner = owner;
		shot.Direction = rotation.Forward;
		shot.Damage = damage;
		shot.WorldDamage = worldDamage > 0 ? worldDamage : damage;
		shot.Life = life;
		shot.Object.WorldPosition = start;
		shot.Object.WorldRotation = rotation * Rotation.FromYaw( -90 );
		shot.Object.Enabled = true;
	}

	protected override void OnFixedUpdate()
	{
		if ( active == 0 || !Networking.IsHost ) return;
		for ( int i = 0; i < pool.Length; i++ )
		{
			ref var shot = ref pool[i];
			if ( shot.Life <= 0 ) continue;
			var from = shot.Object.WorldPosition;
			var to = from + shot.Direction * (1000 * PcMeshes.Scale * Math.Min( Time.Delta, shot.Life ));
			var ray = Scene.Trace.Ray( from, to );
			if ( shot.Owner.IsValid() ) ray = ray.IgnoreGameObjectHierarchy( shot.Owner );
			var trace = ray.Run();
			shot.Life -= Time.Delta;
			if ( trace.Hit )
			{
				shot.Life = 0;
				var owner = shot.Owner.IsValid() ? shot.Owner : GameObject;
				owner.GetComponent<Snowspeeder>()?.RecordHit();
				var hit = trace.GameObject;
				if ( hit.IsValid() )
				{
					var info = new DamageInfo( shot.Damage, owner, owner )
						{ Position = trace.EndPosition, Origin = from, Normal = trace.Normal };
					IDamageable victim = hit.GetComponentInParent<Snowspeeder>();
					victim ??= hit.GetComponentInParent<Swoop>();
					victim ??= hit.GetComponentInParent<Outrider>();
					victim ??= hit.GetComponentInParent<IDamageable>();
					if ( victim != null ) ArmorSource.FlightHit( victim, info, shot.WorldDamage );
				}
			}
			if ( shot.Life <= 0 )
			{
				shot.Object.Enabled = false;
				shot.Owner = null;
				active--;
			}
			else shot.Object.WorldPosition = to;
		}
		if ( active == 0 && users == 0 ) GameObject.Destroy();
	}

	protected override void OnDestroy()
	{
		Source = null;
		Beam = null;
		pool = null;
	}
}
