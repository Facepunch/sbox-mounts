namespace Quake;

public sealed partial class MapTrigger
{
	[Property] public Vector3 TouchDirection { get; set; }
	[Property] public bool AllowMonsters { get; set; }
	[Property] public bool CopperTouch { get; set; }
	[Property] public bool MonstersOnly { get; set; }
	[Property] public bool AllClients { get; set; }
	[Property] public float MinimumFacingDot { get; set; }
	[Property] public Collider ArmField { get; set; }
	[Property] public bool PlatformContact { get; set; }

	private Collider touchingField;
	private readonly List<Collider> touching = [];
	private HashSet<GameObject> activatedClients;
	private double touchTime = -1;

	void ITriggerListener.OnTriggerEnter( Collider self, Collider other )
	{
		if ( !Networking.IsHost || spent || PlatformContact || ShootHealth > 0 ) return;
		touchingField = self;
		Touch( other );
	}

	protected override void OnFixedUpdate()
	{
		if ( !touchingField.IsValid() || Locked || AwaitingUse || spent || !Networking.IsHost ) return;
		if ( next > 0 && (!AllClients || touchTime != Time.NowDouble) ) return;
		touching.Clear();
		touchingField.GetTouching( touching );
		foreach ( var other in touching )
			if ( Touch( other ) && !AllClients ) break;
		if ( touching.Count == 0 ) touchingField = null;
	}

	private bool Touch( Collider other )
	{
		if ( !other.IsValid() || Locked || AwaitingUse ) return false;
		if ( other.GetComponentInParent<PlayerController>() is not { } player )
		{
			if ( (!AllowMonsters && !MonstersOnly) || other.GetComponentInParent<Sandbox.Npcs.BaseNpc>() is not { Health: > 0 } monster ) return false;
			if ( MonstersOnly && monster is not Monster { HasPatrolOrEnemy: true } ) return false;
			if ( TouchDirection != Vector3.Zero && Vector3.Dot( monster.WorldRotation.Forward, TouchDirection ) < MinimumFacingDot ) return false;
			Activate( monster.GameObject );
			return true;
		}
		if ( MonstersOnly || (TouchDirection != Vector3.Zero && Vector3.Dot( player.EyeAngles.Forward, TouchDirection ) < MinimumFacingDot) ) return false;
		if ( CopperTouch && DamageRules.IsDead( player ) ) return false;
		if ( AllClients )
		{
			bool sameTick = touchTime == Time.NowDouble;
			if ( next > 0 && !sameTick ) return false;
			activatedClients ??= [];
			if ( !sameTick ) activatedClients.Clear();
			if ( !activatedClients.Add( player.GameObject ) ) return false;
			touchTime = Time.NowDouble;
			Fire( player.GameObject, sameTick );
		}
		else Activate( player.GameObject );
		return true;
	}
}
