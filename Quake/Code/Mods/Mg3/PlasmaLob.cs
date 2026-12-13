namespace Quake.Mods.Mg3;

public sealed partial class DancingGod
{
	[Property] public Model Plasma { get; set; }
	[Property] public Model Puddle { get; set; }
	[Property] public Model Spark { get; set; }
	[Property] public string LobSound { get; set; }

	private static readonly int[] LobAngles = [0, 1, -3, 2, -2, 3, -1, 4, 2, -1, -3, 2, -4];
	private int lob = LobAngles.Length;
	private Vector3 lobOrigin;
	private TimeSince barrageAge;

	private void StartBarrage()
	{
		lobOrigin = WorldPosition;
		barrageAge = 0;
		lob = 0;
	}

	private void UpdateBarrage()
	{
		if ( !enemy.IsValid() || Plasma is not { IsError: false } ) return;
		while ( lob < LobAngles.Length && barrageAge >= 0.1f * (lob + 1) )
		{
			var direction = (WorldRotation * Rotation.FromYaw( LobAngles[lob] * 6 )).Forward;
			float distance = lobOrigin.Distance( enemy.WorldPosition + Vector3.Up * 24 );
			var go = new GameObject( true, "Plasma lob" ) { WorldPosition = lobOrigin + Vector3.Up * 50 + direction * 48 };
			go.Tags.Add( "projectile" );
			go.AddComponent<ModelRenderer>().Model = Plasma;
			var shot = go.AddComponent<PlasmaLob>();
			shot.Boss = this;
			shot.Velocity = (direction * (System.MathF.Max( 200, distance * 0.8f ) + 25 * lob)).WithZ( 200 );
			if ( Networking.IsActive ) go.NetworkSpawn();
			if ( LobSound is not null ) MapAudio.Play( LobSound, lobOrigin );
			lob++;
		}
	}
}

[Hide]
public sealed class PlasmaLob : Component
{
	internal DancingGod Boss { get; set; }
	internal Vector3 Velocity;
	private TimeSince age = 0;
	private bool landed, sparked;
	private readonly LightningBeam beam = new();

	protected override void OnFixedUpdate()
	{
		if ( !Networking.IsHost ) return;
		if ( !Boss.IsValid() || age > 30 ) { GameObject.Destroy(); return; }
		if ( landed )
		{
			if ( age < 2 ) return;
			if ( !sparked )
			{
				ShowSpark( Boss.Spark, WorldPosition );
				sparked = true;
			}
			if ( age < 2.1f ) return;
			PaletteBurst.Show( WorldPosition, Boss.EyeDeathColors );
			Blast.Damage( this, GameObject, WorldPosition, 100 );
			GameObject.Destroy();
			return;
		}
		Velocity += Vector3.Down * (800 * Time.Delta);
		var hit = ProjectileTrace.Move( this, Velocity.Normal, Velocity.Length * Time.Delta, Boss.GameObject );
		if ( !hit.Hit && !hit.StartedSolid ) return;
		if ( hit.GameObject?.GetComponentInParent<IDamageable>() is { } target )
		{
			target.OnDamage( new DamageInfo( 10, Boss.GameObject, GameObject ) { Position = hit.EndPosition } );
			GameObject.Destroy();
			return;
		}
		landed = true;
		age = 0;
		WorldRotation = Rotation.FromYaw( Game.Random.Float( 0, 360 ) );
		GetComponent<ModelRenderer>().Model = Boss.Puddle;
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	private void ShowSpark( Model model, Vector3 position )
	{
		if ( !Application.IsHeadless ) beam.Show( Scene.SceneWorld, model, position, position + Vector3.Up * 500 );
	}

	protected override void OnDisabled() => beam.Clear();
}
