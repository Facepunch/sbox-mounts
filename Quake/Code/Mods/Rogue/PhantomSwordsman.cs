using Sandbox.Animation;
using Sandbox.Npcs.Schedules;
using Sandbox.Npcs.Tasks;

namespace Quake.Mods.Rogue;

public sealed class PhantomSwordsman : Monster
{
	[Property] public float WakeDelay { get; set; } = 10;
	[Property] public Graph Slash { get; set; }
	[Property] public string SwingSound { get; set; }
	[Property] public string FallSound { get; set; }
	[Sync( SyncFlags.FromHost )] private bool Awake { get; set; }
	[Sync( SyncFlags.FromHost )] private TimeUntil SlashEnds { get; set; }
	private GameObject victim;
	private int nextHit;
	private bool hurt;
	private PointLight glow;
	protected override float GibThreshold => float.NegativeInfinity;

	private sealed class Waking : BaseSchedule
	{
		public override int Priority => SchedulePriorities.Combat;
		public override bool Interruptible => false;
		protected override void OnStart() => AddTask( new WaitTask( ((PhantomSwordsman)Npc).WakeDelay ) );
		protected override void OnEnd() => ((PhantomSwordsman)Npc).Awake = true;
	}

	protected override BaseSchedule SelectSchedule()
	{
		var schedule = base.SelectSchedule();
		if ( !Awake && schedule is CombatEngageSchedule ) return GetSchedule<Waking>();
		return schedule;
	}

	protected override void OnPain( float damage )
	{
		if ( hurt ) return;
		hurt = true;
		Awake = true;
		victim = null;
		SlashEnds = 0;
		EndCurrentSchedule();
	}

	protected override void BeginWeaponAttack()
	{
		if ( !Networking.IsHost || !Awake || SlashEnds > 0 || !Senses.IsValid() ) return;
		victim = Senses.FindBestTarget();
		if ( !victim.IsValid() ) return;
		nextHit = 0;
		SlashEnds = 1;
		PlayVoice( SwingSound );
		Movement?.MoveTo( victim.WorldPosition, 32, 140, victim );
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( Health <= 0 || !Renderer.IsValid() ) return;
		if ( Networking.IsHost && victim.IsValid() )
		{
			while ( nextHit < 3 && SlashEnds <= 0.6f - 0.1f * nextHit )
			{
				nextHit++;
				if ( victim.IsValid() && WorldPosition.DistanceSquared( victim.WorldPosition ) <= 60 * 60 )
					Hit( victim, (Game.Random.Float() + Game.Random.Float() + Game.Random.Float()) * 3 );
			}
			if ( nextHit == 3 ) victim = null;
		}
		if ( Awake && !Application.IsHeadless && !glow.IsValid() )
		{
			glow = Renderer.GameObject.AddComponent<PointLight>();
			glow.Radius = 200;
			glow.Shadows = false;
		}
		var graph = SlashEnds > 0 ? Slash : Awake && IsTravelling ? Run : Idle;
		if ( Renderer.Animation.Graph != graph ) Renderer.Animation.Graph = graph;
	}

	protected override void ConfigureCorpse( GameObject corpse )
	{
		if ( FallSound is not null ) MapAudio.Play( FallSound, corpse.WorldPosition, 0.5f, 0.6f );
	}
}

public sealed class PhantomSlash : MonsterAttack { }
