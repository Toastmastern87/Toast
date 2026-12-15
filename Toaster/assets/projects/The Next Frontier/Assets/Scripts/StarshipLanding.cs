using System;

using Toast;

namespace TheNextFrontier
{
	public enum CargoState
    {
        None,
        UnloadingCargo,
        UnloadedCargo,
        LoadingCargo
    }
	
    public class StarshipLanding : Entity
    {   	
        private enum LandingState
        {
            Orbit,              // Coasting in orbit, engines off
            DeorbitAlign,		// Aligning for Deorbit
            DeorbitChill,       // Aligned retrograde, chilling the engine
            DeorbitBurn,        // Engine burning retrograde until periapsis reaches the target; holds retrograde after cutoff
            ReentryAlign,       // After the burn: pitching back toward nose-up until the belly faces the direction of travel
            Coast,              // Holding belly-first while coasting down to the entry interface
            ReentryInterface,   // In the atmosphere: holding the entry attitude until the laser altimeter locks
            BellyFlopFreeFall,  // Belly flop, engines off, holding the entry attitude, monitoring the flip trigger
            FinalApproach,      // Last stretch of the belly flop, monitoring the flip trigger
            FlipPrepare,        // Gimbal to the flip angle and flaps to the nose-up pose before ignition
            FlipInitiate,       // Engines on, gimbal offset, turning toward the landing lean
            FlipArrest,         // Gimbal hold stopping the turn at the landing lean
            LandingBurn,        // Braking down, leaning back against the sideways speed and easing upright
            TerminalDescent,    // Last stretch on one engine, upright, slow descent to touchdown
            Landed              // Touchdown — engines off
        }

        private enum AttitudeMode
        {
            RCS,                // only the RCS steers; the flaps rest in trim
            RCSAndFlaps,        // the flaps steer, and the RCS still fires when the error leaves its deadband
            Flaps,              // "Flaps have control": the flaps alone
            Engines             // from the flip on, the gimbal flies the ship
        }

        // --- Orbit ---
        public float OrbitStartAltitude = 100000.0f;  

        // --- Altitude sources (all states) ---
        public float LaserAcquireAltitude = 45000.0f;
        public float LaserLockAltitude = 35000.0f;

        // --- Flip trigger (BellyFlopFreeFall) ---
        public float LandingBurnPlanThrottle = 0.5f;
        public float SafetyMarginMeters = 300.0f;    // Extra altitude buffer above computed minimum
        public float FlipLeadTime = 3.0f;

        // --- Flip trigger (BellyFlopFreeFall, FinalApproach) ---
        public float FinalApproachAltitude = 3000.0f;

        // --- Flip (FlipPrepare, FlipInitiate) ---
        public float FlipGimbalAngleDeg = -15.0f;    // Gimbal to initiate flip (negative = toward heat shield)
        public float FlipThrottle = 0.5f;            // Throttle during flip
        public float FlipBrakeMargin = 1.5f;

        // --- Arrest (FlipArrest) ---
        public float ArrestThrottle = 0.1f;
        public float MinArrestThrottle = 0.1f;
        public float AngVelDeadband = 2.0f;          // deg/s — "rotation stopped" threshold

        // --- Attitude control (FlipArrest, LandingBurn, TerminalDescent) ---
        public float MaxArrestGimbal = 15.0f;        // Max gimbal magnitude during arrest (degrees)
        public float GimbalHoldFrequency = 1.5f;
        public float GimbalHoldDamping = 1.0f;

        // --- Landing from a sideways fall (FlipInitiate, FlipArrest, LandingBurn) ---
        public float LandingLeanGain = 3.0f;
        public float LandingLeanSpeedFloor = 50.0f;
        public float MaxLandingLean = 70.0f;

        // --- Terminal descent (TerminalDescent) ---
        public float TerminalDescentAltitude = 50.0f;
        public float TerminalDescentSpeed = 5.0f;
        public float TerminalDescentGain = 1.0f;
        public int TerminalDescentEngineCount = 1;
        public float TerminalTiltGain = 4.0f;
        public float TerminalMaxTilt = 3.0f;
        public float TerminalTiltFadeAltitude = 15.0f;
        public float TerminalUprightAltitude = 5.0f;
        public float TargetTouchdownSpeed = 2.0f;    // m/s at ground contact
        public float LegDeployAltitude = 10.0f; 

        // --- Engines (all powered states) ---
        public float MaxThrustNewtons = 2200000.0f;  // Single Raptor-class engine
        public int ActiveEngineCount = 3;            // Engines lit at ignition and in the landing burn

        // --- Engine effects: ignition ramp, sound, ground dust ---
        public float IgnitionRampTime = 0.5f;
        public float IgnitionLifeTimeStart = 0.01f;
        public float IgnitionIntensityStart = 0.5f;
        public float IgnitionSpawnDelayMult = 4.0f;
        public float RaptorSoundMinVolume = 0.4f;
        public float RaptorSoundMinPitch = 0.9f;
        public float RaptorSoundMaxPitch = 1.1f;
        public float RaptorSoundResponse = 0.15f;
        public float DustPlumeReachMargin = 1.4f;
        public float DustSpawnDelayFar = 0.0f;
        public float DustSpawnDelayNear = 0.0f;
        public float DustOutwardFar = 0.0f;
        public float DustOutwardNear = 0.0f;
        public float DustUpwardFar = 0.0f;
        public float DustUpwardNear = 0.0f;
        public float EngineShutdownInterval = 2.0f;  

        // --- Flaps ---
        public float AftFlapFoldedAngle = 70.0f;
        public float ForwardFlapFoldedAngle = 50.0f;
        public float FlapSlewRate = 20.0f;
        public float ForwardFlapArea = 14.0f;
        public float AftFlapArea = 35.0f;
        public float ForwardFlapCenterHeight = 17.9f;
        public float AftFlapCenterHeight = -20.6f;
        public float ForwardFlapCenterOut = 4.8f;
        public float AftFlapCenterOut = 6.4f;
        public float FlapForceCoefficient = 2.2f;
        public float FlapHoldFrequency = 0.5f;
        public float FlapHoldDamping = 0.8f;
        public float FlapHelpAccel = 0.05f;
        public float FlapModeHysteresis = 0.1f;

        // --- Flap attitude control (entry and belly flop from orbit) ---
        public float ForwardFlapSteerAngle = 20.0f;

        // --- Vents ---
        public float CommonDomeVentPostLandingTime = 30.0f;
        public float HeaderVentDuration = 60.0f;
        public float VentLandedLifeTime = 0.6f;            // s
        public float VentLandedSpawnDelay = 0.0015f;       // s
        public float VentLandedGrowRate = 10.0f;
        public float VentFastSpeed = 360.0f;            // m/s
        public float VentFastLifeTime = 0.1f;           // s
        public float VentFastSpawnDelay = 0.0005f;      // s
        public float VentFastGrowRate = 20.0f;
        public float AftVentStartAltitude = 15000.0f;
        public float VentVacuumLifeTime = 0.1f;
        public float VentVacuumSpawnDelay = 0.0005f;
        public float VentVacuumGrowRate = 15.0f;
        public float VentVacuumDirectionalJitter = 2.0f; 

        // --- Cargo (Landed) ---
        public float RampApproachDistance = 3.0f;
        public float SlopeDistance = 5.0f;
        public float ClearDistance = 3.0f;
        public float SlopeAngle = 20.0f;
        public float CargoTranslationSpeed = 1.0f;
        public float CargoRotationSpeed = 30.0f;

        // --- RCS ---
        public float RCSThrustNewtons = 4000.0f;
        public float RCSNoseHeight = 20.0f;
        public float RCSTailHeight = -22.0f;
        public float RCSMinPulseTime = 0.05f;
        public float RCSMaxPulseTime = 0.25f;
        public float RCSMinPulseGap = 0.15f;
        public float RCSPitchAccel = 0.497f;

        // --- Pitch Hold ---
        public float MaxPitchRate = 2.0f;
        public float PitchHoldDeadband = 0.5f;
        public float PitchRateDeadband = 0.05f;
        public float PitchBrakeMargin = 0.7f;
        public float PitchAlignTolerance = 1.0f;
        public float PitchAlignRateTolerance = 0.05f;

        // --- Deorbit ---
        public float DeorbitTurnDirection = 1.0f;
        public float EngineChillTime = 30.0f;
        public float TargetPeriapsisAltitude = 40000.0f;
        public float DeorbitThrottle = 0.4f;
        public int DeorbitEngineCount = 1;
        public float DeorbitTaperAltitude = 20000.0f;

        // --- Entry (ReentryAlign, Coast, ReentryInterface) ---
        public float EntryInterfaceAltitude = 125000.0f;
        public float EntryAngleOfAttack = 73.3f; 

        private float mLandedTime = -1f;                      // -1 = hasn't landed yet

        private Entity mDustKickupEntity;
        private ParticlesComponent mDustParticles;
        private TransformComponent mDustTransform;

        // Authored "full throttle" values, captured once so the ramp has a target.
        private float mFullLifeTime;
        private float mFullSpawnDelay;
        private float mFullStartIntensity;
        private float mIgnitionTime = -1f;          // -1 = engines have never fired

		private AudioComponent mRaptorSound;
		private float mRaptorSoundLevel = 0f;

        private TransformComponent mShipTransform;
        private RigidBodyComponent mRigidBody;
        private BoxColliderComponent mBoxCollider;
        private MeshComponent mMesh;

        private Entity mStarship;
        private Entity mRS1;
        private Entity mRS2;
        private Entity mRS3;

        private TransformComponent mRaptorSea1TC;
        private TransformComponent mRaptorSea2TC;
        private TransformComponent mRaptorSea3TC;

        private TransformComponent mForwardFlapLeftTC;
        private TransformComponent mForwardFlapRightTC;
        private TransformComponent mAftFlapLeftTC;
        private TransformComponent mAftFlapRightTC;
        
        private Quaternion mForwardFlapLeftRest;
        private Quaternion mForwardFlapRightRest;
        private Quaternion mAftFlapLeftRest;
        private Quaternion mAftFlapRightRest;
        private AttitudeMode mAttitudeMode = AttitudeMode.RCS;
        private bool mFlapsHaveControlLogged = false;
        private UITextComponent mAttitudeModeText;

        private ParticlesComponent mRS1Particles;
        private ParticlesComponent mRS2Particles;
        private ParticlesComponent mRS3Particles;
        private ParticlesComponent mAftVent1;
        private ParticlesComponent mAftVent2;
        private ParticlesComponent mCommonDomeVent1;
        private ParticlesComponent mCommonDomeVent2;
        private ParticlesComponent mHeaderVent1;
        private ParticlesComponent mHeaderVent2;

        private ParticlesComponent mRCSNoseBelly;
        private ParticlesComponent mRCSNoseBack;
        private ParticlesComponent mRCSTailBelly;
        private ParticlesComponent mRCSTailBack;
        private float mRCSPulseCommand = 0.0f;
        private float mRCSPulseLeft = 0.0f;       
        private bool mRCSFiredThisFrame = false;
        private float mRCSNextPulseTime = 0.0f;
        private float mDeorbitPitchSign = 0.0f;
        private float mChillStartTime = -1.0f;
        private float mDeorbitBurnStartTime = -1.0f;
        private float mDeorbitBurnStartSpeed = 0.0f;
        private float mEntryNoseSide = -1.0f;
        private float mDeorbitBurnEndTime = -1.0f;

        private Entity mStarshipInfoPanel;
        private Entity mVelocityEntity;
        private Entity mAltitudeEntity;
        private Entity mUnloadCargoButton;
        private Entity mLoadCargoButton;
        private UIPanelComponent mPanel;
        private UITextComponent mVelocityText;
        private UITextComponent mAltitudeText;
        private UIButtonComponent mUnloadCargoButtonComponent;
        private UIButtonComponent mLoadCargoButtonComponent;
        private UIButtonComponent mBeginDescentButtonComponent;
        private TransformComponent mPanelTransform;

        private LandingState landingState = LandingState.Landed;
        private float GimbalTrackingRate = 90.0f;
        private float elapsedTime = 0.0f;
        private Vector3 flipAxis;
        private float lastPitch = 180f;
        private float smoothedAngVel = 0.0f;
        private bool mFlipTriggerArmed = false;

        // --- Engine control state ---
        private float currentThrottle = 0.0f;
        private bool enginesActive = false;
        private int mLitEngineCount = 0;
        private const float MinEngineThrottle = 0.05f;  

        private bool mLegsDeployed = false;

        private float mTotalTime;

        private CargoState mCargoState = CargoState.None;
        private enum UnloadingStep { Idle, AnimationPlaying, ToRamp, RotateDown, DownSlope, RotateUp, Clear, Done }
        private UnloadingStep mUnloadingSequence = UnloadingStep.Idle;
        
        private Entity mCargoOne;
        private Entity mCargoTwo;
        private TransformComponent mCargoOneTC;
        private TransformComponent mCargoTwoTC;
        private MoveableComponent mCargoOneMC;
        private MoveableComponent mCargoTwoMC;
        
        private UITextComponent mStateText;
        private UITextComponent mRadarModeText;

        private float mLastEngineShutdownTime = -1f; 

        private Vector3 ForwardFlapHingeAxis = new Vector3(1.749f, 5.787f, -0.627f);

        private ParticlesComponent[] mVents;
        private float[] mVentInheritScale;
        private float[] mVentDrag;
        private float[] mVentTurbulence;
        private float[] mVentDirectionalJitter;     

        private CSVLog mTelemetryLog;

        void OnCreate()
        {       	
            mStarship = this;
            mRS1 = FindChildEntityByName(this.Name, "RaptorSea1");
            mRS2 = FindChildEntityByName(this.Name, "RaptorSea2");
            mRS3 = FindChildEntityByName(this.Name, "RaptorSea3");

            mStarshipInfoPanel = FindChildEntityByName(mStarship.GetComponent<TagComponent>().Tag, "InfoPopup");
            mPanel = mStarshipInfoPanel.GetComponent<UIPanelComponent>();
            mVelocityEntity = mStarshipInfoPanel.FindDecententByName(mStarshipInfoPanel.ID, "VelocityValueText");
            mAltitudeEntity = mStarshipInfoPanel.FindDecententByName(mStarshipInfoPanel.ID, "AltitudeValueText");
            mUnloadCargoButton = mStarshipInfoPanel.FindDecententByName(mStarshipInfoPanel.ID, "UnloadCargoButton");
            mLoadCargoButton = mStarshipInfoPanel.FindDecententByName(mStarshipInfoPanel.ID, "LoadCargoButton");
            mPanelTransform = mStarshipInfoPanel.GetComponent<TransformComponent>();
            mVelocityText = mVelocityEntity.GetComponent<UITextComponent>();
            mAltitudeText = mAltitudeEntity.GetComponent<UITextComponent>();
            mUnloadCargoButtonComponent = mUnloadCargoButton.GetComponent<UIButtonComponent>();
            mLoadCargoButtonComponent = mLoadCargoButton.GetComponent<UIButtonComponent>();
            Entity beginDescentButton = mStarshipInfoPanel.FindDecententByName(mStarshipInfoPanel.ID, "LandButton");
            if (beginDescentButton != null)
                mBeginDescentButtonComponent = beginDescentButton.GetComponent<UIButtonComponent>();
            else
                Toast.Console.LogWarning("[Landing] no 'LandButton' under InfoPopup, the descent can't be started from the UI");
            mTotalTime = 0.0f;

            mRigidBody = this.GetComponent<RigidBodyComponent>();
            mShipTransform = this.GetComponent<TransformComponent>();
            mBoxCollider = this.GetComponent<BoxColliderComponent>();
            mMesh = this.GetComponent<MeshComponent>();

            mRaptorSea1TC = mRS1.GetComponent<TransformComponent>();
            mRaptorSea2TC = mRS2.GetComponent<TransformComponent>();
            mRaptorSea3TC = mRS3.GetComponent<TransformComponent>();

            mForwardFlapLeftTC = FindChildEntityByName(this.Name, "ForwardFlapLeft").GetComponent<TransformComponent>();
            mForwardFlapRightTC = FindChildEntityByName(this.Name, "ForwardFlapRight").GetComponent<TransformComponent>();
            mAftFlapLeftTC = FindChildEntityByName(this.Name, "AftFlapLeft").GetComponent<TransformComponent>();
            mAftFlapRightTC = FindChildEntityByName(this.Name, "AftFlapRight").GetComponent<TransformComponent>();

            mForwardFlapLeftRest = mForwardFlapLeftTC.Rotation;
            mForwardFlapRightRest = mForwardFlapRightTC.Rotation;
            mAftFlapLeftRest = mAftFlapLeftTC.Rotation;
            mAftFlapRightRest = mAftFlapRightTC.Rotation;

            mRS1Particles = mRS1.GetComponent<ParticlesComponent>();
            mRS2Particles = mRS2.GetComponent<ParticlesComponent>();
            mRS3Particles = mRS3.GetComponent<ParticlesComponent>();

            mCargoState = CargoState.None;

            mFullLifeTime = mRS1Particles.MaxLifeTime;
            mFullSpawnDelay = mRS1Particles.SpawnDelay;
            mFullStartIntensity = mRS1Particles.StartIntensity;

            mDustKickupEntity = FindChildEntityByName(this.Name, "DustKickup");
            mDustParticles = mDustKickupEntity.GetComponent<ParticlesComponent>();
            mDustTransform = mDustKickupEntity.GetComponent<TransformComponent>();

            mAftVent1 = FindChildEntityByName(this.Name, "AftVent1").GetComponent<ParticlesComponent>();
            mAftVent2 = FindChildEntityByName(this.Name, "AftVent2").GetComponent<ParticlesComponent>();
            mCommonDomeVent1 = FindChildEntityByName(this.Name, "CommonDomeVent1").GetComponent<ParticlesComponent>();
            mCommonDomeVent2 = FindChildEntityByName(this.Name, "CommonDomeVent2").GetComponent<ParticlesComponent>();
            mHeaderVent1 = FindChildEntityByName(this.Name, "HeaderVent1").GetComponent<ParticlesComponent>();
            mHeaderVent2 = FindChildEntityByName(this.Name, "HeaderVent2").GetComponent<ParticlesComponent>();

            mRCSNoseBelly = FindChildEntityByName(this.Name, "RCSNoseBelly").GetComponent<ParticlesComponent>();
            mRCSNoseBack = FindChildEntityByName(this.Name, "RCSNoseBack").GetComponent<ParticlesComponent>();
            mRCSTailBelly = FindChildEntityByName(this.Name, "RCSTailBelly").GetComponent<ParticlesComponent>();
            mRCSTailBack = FindChildEntityByName(this.Name, "RCSTailBack").GetComponent<ParticlesComponent>();
            
            Entity raptorSoundEntity = FindChildEntityByName(this.Name, "RaptorAudio");
            if(raptorSoundEntity != null)
           		mRaptorSound = raptorSoundEntity.GetComponent<AudioComponent>();
           	else
           		Toast.Console.LogWarning("[Landing] no 'RaptorSound' child entity, the raptor engines will be silent");
            
            // Set up cargo data
            mCargoOne = this.FindDecententByName(mStarship.ID, "Rover1");
            mCargoTwo = this.FindDecententByName(mStarship.ID, "Rover2");
            mCargoOneTC = mCargoOne.GetComponent<TransformComponent>();
            mCargoTwoTC = mCargoTwo.GetComponent<TransformComponent>();
            mCargoOneMC = mCargoOne.GetComponent<MoveableComponent>();
            mCargoTwoMC = mCargoTwo.GetComponent<MoveableComponent>();
            
            Entity stateEntity = mStarshipInfoPanel.FindDecententByName(mStarshipInfoPanel.ID, "StateValueText");
            if(stateEntity != null)
            	mStateText = stateEntity.GetComponent<UITextComponent>();
            else
            	Toast.Console.LogWarning("[Landing] no 'StateValueText' under InfoPopup, the flight state will not be shown");
            	
            Entity radarModeEntity = mStarshipInfoPanel.FindDecententByName(mStarshipInfoPanel.ID, "RadarModeValueText");
            if(radarModeEntity != null)
            	mRadarModeText = radarModeEntity.GetComponent<UITextComponent>();
            else
 				Toast.Console.LogWarning("[Landing] no 'RadarModeValueText' under InfoPopup, the radar mode will not be shown");

            Entity attitudeModeEntity = mStarshipInfoPanel.FindDecententByName(mStarshipInfoPanel.ID, "AttitudeModeValueText");
            if(attitudeModeEntity != null)
            	mAttitudeModeText  = attitudeModeEntity.GetComponent<UITextComponent>();
            else
            	Toast.Console.LogWarning("[Landing] no 'AttitudeModeValueText' under InfoPopup, the attitude control mode will not be shown");

            if(mAttitudeModeText != null)
                mAttitudeModeText.Text = GetAttitudeModeName(mAttitudeMode);

            if (GetRadialAltitude() > OrbitStartAltitude)
            {
                landingState = LandingState.Orbit;
                InitCircularOrbit();
            }
            else
            {
                Toast.Console.LogWarning($"[Landing] Starting below OrbitStartAltitude ({OrbitStartAltitude / 1000.0f:F0}km): the landing sequence only runs from orbit, so the ship stays idle");
            }

 			if(mStateText != null)
            	mStateText.Text = GetStateDisplayName(landingState);	

            mVents = new ParticlesComponent[] { mAftVent1, mAftVent2, mCommonDomeVent1, mCommonDomeVent2, mHeaderVent1, mHeaderVent2 };
            mVentInheritScale = new float[mVents.Length];
            mVentDrag = new float[mVents.Length];
            mVentTurbulence = new float[mVents.Length];
            mVentDirectionalJitter = new float[mVents.Length];
            for (int i = 0; i < mVents.Length; i++)
            {
                mVentInheritScale[i] = mVents[i].InheritVelocityScale;
                mVentDrag[i] = mVents[i].Drag;
                mVentTurbulence[i] = mVents[i].TurbulenceStrength;
                mVentDirectionalJitter[i] = mVents[i].DirectionalJitter;
            }

            SetFlapsTrim();
        }

        void OnDestroy()
        {
            if(mTelemetryLog != null)
                mTelemetryLog.Stop();
        }

        bool OnEvent(Event e)
        {
            if (e.IsMouseButtonPressed(MouseCode.ButtonLeft))
            {           	
            	mPanel.Visible = true;
            	return false;
            }
                
        	return false;
        }

        void OnUpdate(float ts)
        {
            elapsedTime += ts;

            float radialAltitude = GetRadialAltitude(); 
			float laserBlend = GetLaserBlend(radialAltitude);
			float altitude = GetAltitude();

            float radialVel = GetRadialVelocity();
            float descentSpeed = Math.Max(0.0f, -radialVel);
            float pitch = GetPitchFromVertical();
            float angVel = GetAngularVelocityPitch(pitch, ts);
            float gravity = (float)Planet.Gravity;

            if(IsTelemetryState(landingState))
            {
                if(mTelemetryLog == null)
                    mTelemetryLog = CSVLog.Start("Starship_Reentry", 0.05, "Speed", "Altitude");

                mTelemetryLog.Log(ts, Vector3.Length(mRigidBody.LinearVelocity), radialAltitude);    
            }
            else if(mTelemetryLog != null)
                mTelemetryLog.Stop();

            switch (landingState)
            {
            	case LandingState.Orbit:
                    UpdateOrbit();
            		break;
            	case LandingState.DeorbitAlign:
                    UpdateDeorbitAlign();
            		break;
                case LandingState.DeorbitChill:
                    UpdateDeorbitChill();
                    break;
                case LandingState.DeorbitBurn:
                    UpdateDeorbitBurn();
                    break;    
                case LandingState.ReentryAlign:
                    UpdateReentryAlign();
                    break;
                case LandingState.Coast:
                    UpdateCoast();
                    break;
                case LandingState.ReentryInterface:
                    UpdateReentryInterface(laserBlend);
                    break;
                case LandingState.FinalApproach:
                    UpdateFinalApproach(altitude, descentSpeed, gravity);
                    break;
                case LandingState.BellyFlopFreeFall:
                    UpdateBellyFreeFall(altitude, descentSpeed, pitch, gravity);
                    break;
                case LandingState.FlipPrepare:
                    UpdateFlipPrepare();
                    break;
                case LandingState.FlipInitiate:
                    UpdateFlipInitiate(descentSpeed, pitch);
                    break;
                case LandingState.FlipArrest:
                    UpdateFlipArrest(descentSpeed, pitch, angVel);
                    break;
                case LandingState.LandingBurn:
                    UpdateLandingBurn(altitude, descentSpeed, pitch, gravity);
                    break;
                case LandingState.TerminalDescent:
                    UpdateTerminalDescent(altitude, descentSpeed, pitch, gravity);
                    break;
                case LandingState.Landed:
                    break;
            }

            // Apply thrust from all active engines every frame
            ApplyThrust(ts);
            ApplyRCSPulse(ts);
            ApplyFlapForces(ts);
            UpdateEngineRamp();
            UpdateRaptorSound(ts);
            UpdateGroundDust(altitude);
            UpdateVents(altitude);
            UpdateRCSEffects();
            UpdateCargo();

            // Info Panel
            if (mPanel.Visible)
            {
            	UpdateCargoButtons();
                UpdateFlightButtons();
            	
                if (mTotalTime > 0.05f)
                {
                    float linearVelocity = Vector3.Length(mRigidBody.LinearVelocity);

                    mVelocityText.Text = $"{linearVelocity:F1} m/s";
                    mAltitudeText.Text = $"{altitude:F1} m";
                    
                    if(mRadarModeText != null)
                    	mRadarModeText.Text = laserBlend >= 0.5f ? "Laser" : "Radial";
                }

                if (mTotalTime > 0.2f)
                    mTotalTime -= 0.2f;

                mTotalTime += ts;
            }
        }

        private void UpdateBellyFreeFall(float altitude, float descentSpeed, float pitch, float gravity)
        {
            HoldEntryAttitude();    

            float triggerAlt = ComputeTriggerAltitude(descentSpeed, gravity);
            float approachAltitude = Math.Max(FinalApproachAltitude, triggerAlt);
            if (altitude <= approachAltitude)
                TransitionTo(LandingState.FinalApproach);
        }

        private void UpdateFinalApproach(float altitude, float descentSpeed, float gravity)
        {
            HoldEntryAttitude();

            float triggerAlt = ComputeTriggerAltitude(descentSpeed, gravity);

            if (altitude <= triggerAlt)
            {
                flipAxis = Vector3.Normalize(mShipTransform.WorldRight);
                TransitionTo(LandingState.FlipPrepare);
            }
        }

        private void UpdateFlipPrepare()
        {
            SetGimbalAngle(FlipGimbalAngleDeg);

            // Check if gimbal is in position
            bool gimbalReady = mRaptorSea1TC.HasReachedTargetRotation(0.1f) && mRaptorSea2TC.HasReachedTargetRotation(0.1f) && mRaptorSea3TC.HasReachedTargetRotation(0.1f);

            if (gimbalReady && FlapsReady())
            {
                TransitionTo(LandingState.FlipInitiate);

                SetEngineActive(true);
            }
        }

        private void UpdateFlipInitiate(float descentSpeed, float pitch)
        {
            float leanTarget = GetLandingLeanDeg(descentSpeed);
            if(leanTarget - pitch <= GetFlipBrakeAngle())
            {
                TransitionTo(LandingState.FlipArrest);
                return;
            }

            SetGimbalAngle(FlipGimbalAngleDeg);
            SetThrottle(FlipThrottle);
        }

        private void UpdateFlipArrest(float descentSpeed, float pitch, float angVel)
        {
            float leanTarget = GetLandingLeanDeg(descentSpeed);

            float pitchNeed = Math.Abs(pitch - leanTarget) / 90.0f;
            float angVelNeed = Math.Abs(angVel) / 100.0f;
            float need = Clamp(Math.Max(pitchNeed, angVelNeed), 0.0f, 1.0f);
            SetThrottle(MinArrestThrottle + need * (ArrestThrottle - MinArrestThrottle));

            UpdateGimbalHold(pitch, leanTarget, MaxArrestGimbal);

            if(Math.Abs(pitch - leanTarget) < 6.0f && Math.Abs(angVel) < AngVelDeadband)
            {
                TransitionTo(LandingState.LandingBurn);
                return;
            }

            if(descentSpeed < 2.0f * TerminalDescentSpeed)
            {
                Toast.Console.LogWarning($"[Landing] Arrest handed over early: descent slowed to {descentSpeed:F1} m/s with lateral={GetLateralSpeedInPlane():F1} m/s");
                TransitionTo(LandingState.LandingBurn);
            }
        }

		private float GetLateralSpeedInPlane()
		{
		    Vector3 radialUp = GetRadialUp();
		    Vector3 lateralDir = Vector3.Normalize(Vector3.Cross(flipAxis, radialUp));
		    return Vector3.Dot(mRigidBody.LinearVelocity, lateralDir);
		}

        private float GetLandingLeanDeg(float descentSpeed)
        {
            float sideways = -GetLateralSpeedInPlane();
            float lean = (float)Math.Atan(LandingLeanGain * sideways / (descentSpeed + LandingLeanSpeedFloor)) * (180.0f / (float)Math.PI);
            return Clamp(lean, -MaxLandingLean, MaxLandingLean);
        }

        private void UpdateLandingBurn(float altitude, float descentSpeed, float pitch, float gravity)
        {
            float heightAboveTerminal = altitude - TerminalDescentAltitude;
            if(heightAboveTerminal <= 1.0f)
            {
                TransitionTo(LandingState.TerminalDescent);
                return;
            }

            float lean = GetLandingLeanDeg(descentSpeed);
            float cosLean = Math.Max((float)Math.Cos(lean * Math.PI / 180.0), 0.1f);

            float desiredDecel = (descentSpeed * descentSpeed - TerminalDescentSpeed * TerminalDescentSpeed) / (2.0f * heightAboveTerminal);
            float totalThrust = MaxThrustNewtons * mLitEngineCount;
            float throttle = (desiredDecel + gravity) * mRigidBody.Mass / (totalThrust * cosLean);

            if(throttle < MinEngineThrottle && TryShutDownOneEngine())
            {
                totalThrust = MaxThrustNewtons * mLitEngineCount;
                throttle = (desiredDecel + gravity) * mRigidBody.Mass / (totalThrust * cosLean);
            }

			SetThrottle(Clamp(throttle, MinEngineThrottle, 1.0f));
            UpdateGimbalHold(pitch, lean, MaxArrestGimbal * 0.5f);
        }

        private void UpdateTerminalDescent(float altitude, float descentSpeed, float pitch, float gravity)
        {
            UpdateLegDeployment(altitude);

            float heightFraction = Clamp(altitude / Math.Max(TerminalDescentAltitude, 1.0f), 0.0f, 1.0f);
            float targetSpeed = TargetTouchdownSpeed + (TerminalDescentSpeed - TargetTouchdownSpeed) * heightFraction;

            TryShutDownOneEngine();

            float extraDecel = TerminalDescentGain * (descentSpeed - targetSpeed);
            float totalThrust = MaxThrustNewtons * mLitEngineCount;
            float throttle = (gravity + extraDecel) * mRigidBody.Mass / totalThrust;
            SetThrottle(Clamp(throttle, MinEngineThrottle, 1.0f));

            float fadeBand = Math.Max(TerminalTiltFadeAltitude - TerminalUprightAltitude, 0.1f);
            float leanFraction = Clamp((altitude - TerminalUprightAltitude) / fadeBand, 0.0f, 1.0f);
            float maxTilt = TerminalMaxTilt * leanFraction;
            float pitchTarget = Clamp(-TerminalTiltGain * GetLateralSpeedInPlane(), -maxTilt, maxTilt);
            UpdateGimbalHold(pitch, pitchTarget, MaxArrestGimbal * 0.5f);

            CheckTouchdown(altitude, descentSpeed, pitch);
        }

        private void UpdateLegDeployment(float altitude)
        {
            if(mLegsDeployed || altitude >= LegDeployAltitude)
                return;

            mMesh.PlayAnimation("LegUnfold");
            mBoxCollider.Size = new Vector3(8.0f, 25.954125f, 5.3f);
            mBoxCollider.Offset = new Vector3(0.0f, -0.70825f, 0.0f);
            mLegsDeployed = true;
            Toast.Console.LogInfo($"[Landing] Legs deploying at altitude={altitude:F0}m");
        }

        private float GetEngineLever()
        {
            return mRigidBody.CenterOfMass.Y - mRaptorSea1TC.Translation.Y;
        }

        private float GetFlipBrakeAngle()
        {
            float rate = Math.Abs(GetPitchRateDeg());
            float brakeThrust = MaxThrustNewtons * mLitEngineCount * ArrestThrottle;
            float brakeAccel = brakeThrust * (float)Math.Sin(MaxArrestGimbal * Math.PI / 180.0) *  GetEngineLever() / GetPitchInertia() * (180.0f / (float)Math.PI);
            if(brakeAccel <= 0.0f)
                return 180.0f;

            float swingTime = 2.0f * MaxArrestGimbal / GimbalTrackingRate;
            return (rate * swingTime + rate * rate / (2.0f * brakeAccel)) * FlipBrakeMargin;    
        }

        private void UpdateGimbalHold(float pitch, float targetPitch, float maxGimbal)
        {
            float thrust = MaxThrustNewtons * mLitEngineCount * currentThrottle;
            float lever = GetEngineLever();
            if(!enginesActive || thrust <= 0.0f || lever <= 0.0f)
            {
                SetGimbalAngle(0.0f);
                return;
            }

            float w = GimbalHoldFrequency;
            float pitchAccel = w * w * (targetPitch - pitch) - 2.0f * GimbalHoldDamping * w * GetPitchRateDeg(); 

            float sinGimbal = pitchAccel * ((float)Math.PI / 180.0f) * GetPitchInertia() / (thrust * lever);
            float limit = (float)Math.Sin(maxGimbal * Math.PI / 180.0);
            sinGimbal = Clamp(sinGimbal, -limit, limit);

            SetGimbalAngle(-(float)Math.Asin(sinGimbal) * (180.0f / (float)Math.PI));
        }  

        private void CheckTouchdown(float altitude, float descentSpeed, float pitch)
        {
            if(altitude >= 0.5f || descentSpeed >= TargetTouchdownSpeed + 1.0f)
                return;

            Toast.Console.LogInfo($"[Landing] touchdown at speed={descentSpeed:F2}m/s pitch={pitch:F1}°");

            SetEngineActive(false);
            SetThrottle(0.0f);
            SetGimbalAngle(0.0f);
            mRigidBody.AngularDamping = 2.0f;
            TransitionTo(LandingState.Landed); 
        }

        private void TransitionTo(LandingState newState)
        {
            Toast.Console.LogInfo($"[Landing] Transitioning from {landingState} to {newState}");

            if(newState == LandingState.LandingBurn)
            {
                SetForwardFlapAngle(ForwardFlapFoldedAngle);
                SetAftFlapAngle(AftFlapFoldedAngle);
            }

            if(newState == LandingState.DeorbitAlign)
            {
                float noseUpSign = GetNoseUpPitchSign();
                mDeorbitPitchSign = (DeorbitTurnDirection >= 0.0f ? 1.0f : -1.0f) * noseUpSign;
                Toast.Console.LogInfo($"[Landing] Deorbit turn: nose {(DeorbitTurnDirection >= 0.0f ? "away from" : "toward")} the planet, belly facing {(noseUpSign > 0.0f ? "the planet" : "space")}");
            }

            if(newState == LandingState.DeorbitChill)
            {
                mChillStartTime = GetTime();
                SetGimbalAngle(0.0f);
            }

            if(newState == LandingState.DeorbitBurn)
            {
                SetGimbalAngle(0.0f);
                SetEngineActive(true);
                SetLitEngineCount(1);
                SetThrottle(DeorbitThrottle);

                mDeorbitBurnStartTime = GetTime();
                mDeorbitBurnStartSpeed = Vector3.Length(mRigidBody.LinearVelocity);
                Toast.Console.LogInfo($"[Landing] Deorbit burn: periapsis={GetPeriapsisAltitude() / 1000.0f:F2}km, target={TargetPeriapsisAltitude / 1000.0f:F2}km");
            }

            if (newState == LandingState.ReentryAlign)
            {
                mEntryNoseSide = GetBellyIntoFlowSide();
                Toast.Console.LogInfo($"[Landing] Entry attitude: angle of attack {EntryAngleOfAttack:F0}deg, nose {(mEntryNoseSide > 0.0f ? "away from" : "toward")} the planet");

                if (mEntryNoseSide < 0.0f)
                    Toast.Console.LogWarning("[Landing] The ship's roll only allows belly-first with the nose toward the planet (pitch-only control)");
            }

            if (newState == LandingState.ReentryInterface)
            {
                float speed = Vector3.Length(mRigidBody.LinearVelocity);
                float flightPathAngle = (float)Math.Asin(Clamp(GetRadialVelocity() / Math.Max(speed, 0.001f), -1.0f, 1.0f)) * (180.0f / (float)Math.PI);
                Toast.Console.LogInfo($"[Landing] Entry interface: speed={speed:F1}m/s flight path angle={flightPathAngle:F2}deg, {(GetTime() - mDeorbitBurnEndTime) / 60.0f:F1} min after the burn");
            }

            if (newState == LandingState.FlipPrepare)
            {
                mRigidBody.LiftToDragRatio = 0.0f;
                SetFlapsFlipPose();
                SetAttitudeMode(AttitudeMode.Engines);
            }

            if (newState == LandingState.BellyFlopFreeFall)
            {
                float speed = Vector3.Length(mRigidBody.LinearVelocity);
                float radialVelocity = GetRadialVelocity();
                float sideways = (float)Math.Sqrt(Math.Max(speed * speed - radialVelocity * radialVelocity, 0.0f));
                float flightPathAngle = (float)Math.Asin(Clamp(radialVelocity / Math.Max(speed, 0.001f), -1.0f, 1.0f)) * (180.0f / (float)Math.PI);
                Toast.Console.LogInfo($"[Landing] Belly flop from orbit: speed={speed:F1}m/s ({sideways:F1} sideways, {-radialVelocity:F1} down), flight path angle={flightPathAngle:F2}deg, {(GetTime() - mDeorbitBurnEndTime) / 60.0f:F1} min after the burn");
            }

            if (newState == LandingState.Landed)
            {
                mLegsDeployed = false;
                mLandedTime = GetTime();
            }

            landingState = newState;
            
            if(mStateText != null)
            	mStateText.Text = GetStateDisplayName(newState);
        }
        
        private bool IsInSpace()
        {
        	return landingState == LandingState.Orbit || landingState == LandingState.DeorbitAlign || landingState == LandingState.DeorbitChill || landingState == LandingState.DeorbitBurn || landingState == LandingState.ReentryAlign || landingState == LandingState.Coast;
        }
        
        private bool IsTelemetryState(LandingState state)
        {
            switch(state)
            {
                case LandingState.DeorbitBurn:
                case LandingState.ReentryAlign:
                case LandingState.Coast:
                case LandingState.ReentryInterface:
                case LandingState.BellyFlopFreeFall:
                case LandingState.FinalApproach:
                case LandingState.FlipPrepare:
                case LandingState.FlipInitiate:
                case LandingState.FlipArrest:
                case LandingState.LandingBurn:
                case LandingState.TerminalDescent:
                    return true;

                default:
                    return false;
            }
        }

        private static string GetStateDisplayName(LandingState state)
        {
        	switch(state)
        	{
                case LandingState.Orbit:                return "In Orbit";
                case LandingState.DeorbitAlign:			return "Aligning for Deorbit";
                case LandingState.DeorbitChill:         return "Engine Chill";
                case LandingState.DeorbitBurn:          return "Deorbit Burn";
                case LandingState.ReentryAlign:         return "Aligning for Reentry";
                case LandingState.Coast:                return "Coasting";
        		case LandingState.ReentryInterface: 	return "Reentry Interface";
        		case LandingState.BellyFlopFreeFall: 	return "Belly-Flop";
                case LandingState.FinalApproach:        return "Final Approach";
        		case LandingState.FlipPrepare: 			return "Landing Flip";
        		case LandingState.FlipInitiate: 		return "Landing Flip";
        		case LandingState.FlipArrest: 			return "Landing Flip";
        		case LandingState.LandingBurn: 			return "Landing Burn";
                case LandingState.TerminalDescent:      return "Landing Burn";
        		case LandingState.Landed: 				return "Landed";
        	}
        	
        	return "";
        }

        private static float Clamp(float value, float min, float max)
        {
            return value < min ? min : (value > max ? max : value);
        }

        private static float Lerp(float a, float b, float t)
        {
            return a + (b - a) * Clamp(t, 0f, 1f);
        }

        private float ComputeOrbitalCircularSpeed(double r)
        {
            return (float)Math.Sqrt(Planet.GravitationalParameter / r);            
        }

        private void InitCircularOrbit()
        {
            Vector3 radialUp = GetRadialUp();
            double r = Vector3.Length(mShipTransform.Translation - Planet.Translation);

            Vector3 nose = mShipTransform.WorldUp;
            Vector3 prograde = Vector3.Normalize(nose - radialUp * Vector3.Dot(nose, radialUp));

            float speed = ComputeOrbitalCircularSpeed(r);
            mRigidBody.LinearVelocity = prograde * speed;

            Toast.Console.LogInfo($"[Landing] Orbit initialised: radius={r:F0}m altitude={r - Planet.Radius:F0}m speed={speed:F2}m/s");
        }

        private float GetLandingBurnHeight(float descentSpeed, float horizontalSpeed, float gravity)
        {
            float planAccel = MaxThrustNewtons * ActiveEngineCount * LandingBurnPlanThrottle / mRigidBody.Mass;
            float maxLean = MaxLandingLean * ((float)Math.PI / 180.0f);
            float lean = Math.Min((float)Math.Atan(LandingLeanGain * horizontalSpeed / (descentSpeed + LandingLeanSpeedFloor)), maxLean);

            float upwardDecel = planAccel * (float)Math.Cos(lean) - gravity;
            if(upwardDecel <= 0.1f)
                return 99999.0f;

            float speedToShed = Math.Max(descentSpeed * descentSpeed - TerminalDescentSpeed * TerminalDescentSpeed, 0.0f);
            return speedToShed / (2.0f * upwardDecel);
        }

        private float ComputeTriggerAltitude(float descentSpeed, float gravity)
        {
            float burnHeight = GetLandingBurnHeight(descentSpeed, GetHorizontalSpeed(), gravity);
            if(burnHeight > 99999.0f)
            {
                Toast.Console.LogWarning("[Landing] Insufficient thrust to land at LandingBurnPlanThrottle!");
                return 99999.0f;               
            }

            return descentSpeed * FlipLeadTime + burnHeight + TerminalDescentAltitude + SafetyMarginMeters;
        }
        
        private Vector3 GetRadialUp()
        {
            Vector3 shipPos = mShipTransform.Translation;
            Vector3 planetCenter = Planet.Translation;

            Vector3 radial = new Vector3(shipPos.X - planetCenter.X, shipPos.Y - planetCenter.Y, shipPos.Z - planetCenter.Z);

            // Normalize (with safety for zero-distance edge case)
            float length = (float)Math.Sqrt(radial.X * radial.X + radial.Y * radial.Y + radial.Z * radial.Z);
            if (length < 0.001f)
                return new Vector3(0.0f, 1.0f, 0.0f); // Fallback

            float inv = 1.0f / length;
            return new Vector3(radial.X * inv, radial.Y * inv, radial.Z * inv);
        }

        private float GetRadialVelocity()
        {
            Vector3 velocity = mRigidBody.LinearVelocity; 
            Vector3 radialUp = GetRadialUp();

            // Dot product: project velocity onto the radial direction
            return velocity.X * radialUp.X + velocity.Y * radialUp.Y + velocity.Z * radialUp.Z;
        }
        
        private float GetHorizontalSpeed()
        {
            Vector3 velocity = mRigidBody.LinearVelocity;
            float radial = GetRadialVelocity();
            return (float)Math.Sqrt(Math.Max(Vector3.Dot(velocity, velocity) - radial * radial, 0.0f));
        }

        private float GetRadialAltitude()
        {
        	return mBoxCollider.RadialAltitude;
        }
        
        private float GetLaserAltitude()
        {
			return mBoxCollider.Altitude;
        }
        
        private float GetLaserBlend(float radialAltitude)
        {
        	float range = LaserAcquireAltitude - LaserLockAltitude;
        	
        	if(range <= 0.0f)
        		return radialAltitude <= LaserLockAltitude ? 1.0f : 0.0f;
        		
        	float t = Clamp((LaserAcquireAltitude - radialAltitude) / range, 0.0f, 1.0f);	
        	
        	return t * t * (3.0f - 2.0f * t);
        }
        
        private float GetAltitude()
        {
			float radial = GetRadialAltitude();
			float blend =  GetLaserBlend(radial);
			
			if(blend <= 0.0f)
				return radial;
				
			float laser = GetLaserAltitude();
			
			if(blend >= 1.0f)
				return laser;
				
			return Lerp(radial, laser, blend);	
        }

        private float GetPitchFromVertical()
        {
            Vector3 shipUp = mShipTransform.WorldUp;
            Vector3 radialUp = GetRadialUp();

            // Project the angle onto the flip plane using atan2
            // This gives a smooth, continuous signed angle with no sign detection needed
            float dot = shipUp.X * radialUp.X + shipUp.Y * radialUp.Y + shipUp.Z * radialUp.Z;

            // cross(radialUp, shipUp) projected onto the stored flip axis = sin of the angle
            Vector3 cross = new Vector3(
                radialUp.Y * shipUp.Z - radialUp.Z * shipUp.Y,
                radialUp.Z * shipUp.X - radialUp.X * shipUp.Z,
                radialUp.X * shipUp.Y - radialUp.Y * shipUp.X
            );
            float sinAngle = cross.X * flipAxis.X + cross.Y * flipAxis.Y + cross.Z * flipAxis.Z;

            return (float)Math.Atan2(sinAngle, dot) * (180.0f / (float)Math.PI);
        }

        private void SetEngineActive(bool active)
        {
            if (active && !enginesActive)
                mIgnitionTime = GetTime();

			enginesActive = active;    
            SetLitEngineCount(active ? ActiveEngineCount : 0);
        }

        private void SetLitEngineCount(int count)
        {
            mLitEngineCount = count;
            mRS1Particles.Emitting = count >= 1;
            mRS2Particles.Emitting = count >= 2;
            mRS3Particles.Emitting = count >= 3;
        }

        private bool TryShutDownOneEngine()
        {
            if (mLitEngineCount <= TerminalDescentEngineCount)
                return false;

            if (mLastEngineShutdownTime >= 0.0f && GetTime() - mLastEngineShutdownTime < EngineShutdownInterval)
                return false;

            SetLitEngineCount(mLitEngineCount - 1);
            mLastEngineShutdownTime = GetTime();
            Toast.Console.LogInfo($"[Landing] Engine shutdown: {mLitEngineCount} engine(s) lit");
            return true;
        }

        private void SetGimbalAngle(float degrees, float slewRate = -1f)
        {
            if (slewRate < 0f)
                slewRate = GimbalTrackingRate;  // Default to fast tracking

            mRaptorSea1TC.AngularSpeed = slewRate;
            mRaptorSea1TC.SetTargetRotation(degrees, 0.0f, 0.0f);
            mRaptorSea2TC.AngularSpeed = slewRate;
            mRaptorSea2TC.SetTargetRotation(degrees, 0.0f, 0.0f);
            mRaptorSea3TC.AngularSpeed = slewRate;
            mRaptorSea3TC.SetTargetRotation(degrees, 0.0f, 0.0f);
        }

        private void SetFlapAngle(TransformComponent flap, Quaternion rest, Vector3 hingeAxis, float angleDeg)
        {
            Quaternion fold = Quaternion.FromAxisAngle(hingeAxis, angleDeg);

            flap.AngularSpeed = FlapSlewRate;
            flap.SetTargetRotation(Quaternion.Multiply(fold, rest));
        }

        private void SetAftFlapAngle(float angleDeg)
        {
            Vector3 hinge = new Vector3(0.0f, 1.0f, 0.0f);

            SetFlapAngle(mAftFlapLeftTC, mAftFlapLeftRest, hinge, angleDeg);
            SetFlapAngle(mAftFlapRightTC, mAftFlapRightRest, hinge, -angleDeg);
        }

        private void SetForwardFlapAngle(float angleDeg)
        {
            Vector3 leftHinge = ForwardFlapHingeAxis;
            Vector3 rightHinge = new Vector3(-leftHinge.X, leftHinge.Y, leftHinge.Z);

            SetFlapAngle(mForwardFlapLeftTC, mForwardFlapLeftRest, leftHinge, angleDeg);
            SetFlapAngle(mForwardFlapRightTC, mForwardFlapRightRest, rightHinge, -angleDeg);
        }


        private bool FlapsReady()
        {
            return mForwardFlapLeftTC.HasReachedTargetRotation(0.1f) && mForwardFlapRightTC.HasReachedTargetRotation(0.1f) && mAftFlapLeftTC.HasReachedTargetRotation(0.1f) && mAftFlapRightTC.HasReachedTargetRotation(0.1f);
        }

        private Vector3 GetShipFlow()
        {
            Vector3 velocity = mRigidBody.LinearVelocity;
            if(Vector3.Length(velocity) < 0.001f)
                return new Vector3(0.0f);

            Vector3 flowWorld = Vector3.Normalize(velocity) * -1.0f;
            return Vector3.Rotate(Quaternion.Conjugate(mShipTransform.Rotation), flowWorld);                
        }

        private Vector3 GetFlapNormal(TransformComponent flap, Quaternion rest)
        {
            Quaternion fold = Quaternion.Multiply(flap.Rotation, Quaternion.Conjugate(rest));
            return Vector3.Rotate(fold, new Vector3(0.0f, 0.0f, 1.0f));
        }

        private Vector3 GetFlapForce(Vector3 normal, float area, float q, Vector3 flow)
        {
            float along = Vector3.Dot(flow, normal);
            return normal * (q * FlapForceCoefficient * area * along * Math.Abs(along));
        }

        private float GetPitchTorque(Vector3 forceShip, float height)
        {
            return (height - mRigidBody.CenterOfMass.Y) * forceShip.Z;
        }

        private float GetPitchInertia()
        {
            float rcsTorque = RCSThrustNewtons * (RCSNoseHeight - RCSTailHeight);
            return rcsTorque / Math.Max(RCSPitchAccel * ((float)Math.PI / 180.0f), 0.0001f);
        }

        private Vector3 GetFlapCenter(bool forward, bool left)
        {
            float outward = forward ? ForwardFlapCenterOut : AftFlapCenterOut;
            float height = forward ? ForwardFlapCenterHeight : AftFlapCenterHeight;
            return new Vector3(left ? -outward : outward, height, 0.0f);
        }

        private void ApplyShipForceAt(Vector3 forceShip, Vector3 pointShip, float dt)
        {
            Quaternion shipRot = mShipTransform.Rotation;
            Vector3 point = mShipTransform.Translation + Vector3.Rotate(shipRot, pointShip);

            PhysicsEngine.ApplyLinearImpulseAtPoint(this.ID, Vector3.Rotate(shipRot, forceShip) * dt, point);
        }

        private void ApplyFlapForces(float dt)
        {
            float q = mRigidBody.DynamicPressure;
            if(q <= 0.0f || dt <= 0.0f)
                return;

            Vector3 flow = GetShipFlow();

            Vector3 forwardLeft = GetFlapForce(GetFlapNormal(mForwardFlapLeftTC, mForwardFlapLeftRest), ForwardFlapArea, q, flow);
            Vector3 forwardRight = GetFlapForce(GetFlapNormal(mForwardFlapRightTC, mForwardFlapRightRest), ForwardFlapArea, q, flow);
            Vector3 aftLeft = GetFlapForce(GetFlapNormal(mAftFlapLeftTC, mAftFlapLeftRest), AftFlapArea, q, flow);
            Vector3 aftRight = GetFlapForce(GetFlapNormal(mAftFlapRightTC, mAftFlapRightRest), AftFlapArea, q, flow);

            ApplyShipForceAt(forwardLeft, GetFlapCenter(true, true), dt); 
            ApplyShipForceAt(forwardRight, GetFlapCenter(true, false), dt); 
            ApplyShipForceAt(aftLeft, GetFlapCenter(false, true), dt); 
            ApplyShipForceAt(aftRight, GetFlapCenter(false, false), dt); 
        }

        private float GetAftFlapTrimAngle()
        {
            float com = mRigidBody.CenterOfMass.Y;
            float forwardMoment = ForwardFlapArea * (ForwardFlapCenterHeight - com);
            float aftMoment = AftFlapArea * (com - AftFlapCenterHeight);
            if(forwardMoment <= 0.0f || aftMoment <= 0.0f)
                return 0.0f;

            float cosAngle = (float)Math.Pow(Clamp(forwardMoment / aftMoment, 0.0f, 1.0f), 1.0 / 3.0);   
            return Math.Min((float)Math.Acos(cosAngle) * (180.0f / (float)Math.PI), AftFlapFoldedAngle);
        }

        private void SetFlapsTrim()
        {
            SetForwardFlapAngle(0.0f);
            SetAftFlapAngle(GetAftFlapTrimAngle());
        }

        private void SetFlapsFlipPose()
        {
            SetForwardFlapAngle(0.0f);
            SetAftFlapAngle(AftFlapFoldedAngle);
        }

        private Vector3 GetForwardFlapNormal(float angleDeg, bool left)
        {
            Vector3 hinge = left ? ForwardFlapHingeAxis : new Vector3(-ForwardFlapHingeAxis.X, ForwardFlapHingeAxis.Y, ForwardFlapHingeAxis.Z);
            Quaternion fold = Quaternion.FromAxisAngle(hinge, left ? angleDeg : -angleDeg);
            return Vector3.Rotate(fold, new Vector3(0.0f, 0.0f, 1.0f));
        }

        private float GetForwardFlapsTorque(float angleDeg, float q, Vector3 flow)
        {
            Vector3 force = GetFlapForce(GetForwardFlapNormal(angleDeg, true), ForwardFlapArea, q, flow) + GetFlapForce(GetForwardFlapNormal(angleDeg, false), ForwardFlapArea, q, flow);
            return GetPitchTorque(force, ForwardFlapCenterHeight);
        }

        private Vector3 GetAftFlapNormal(float angleDeg, bool left)
        {
            Quaternion fold = Quaternion.FromAxisAngle(new Vector3(0.0f, 1.0f, 0.0f), left ? angleDeg : -angleDeg);
            return Vector3.Rotate(fold, new Vector3(0.0f, 0.0f, 1.0f));
        }

        private float GetAftFlapsTorque(float angleDeg, float q, Vector3 flow)
        {
            Vector3 force = GetFlapForce(GetAftFlapNormal(angleDeg, true), AftFlapArea, q, flow) + GetFlapForce(GetAftFlapNormal(angleDeg, false), AftFlapArea, q, flow);
            return GetPitchTorque(force, AftFlapCenterHeight);
        }

        private void GetFlapAccelRange(out float towardBack, out float towardBelly)
        {
            towardBack = 0.0f;
            towardBelly = 0.0f;

            float q = mRigidBody.DynamicPressure;
            if(q <= 0.0f)
                return;

            Vector3 flow = GetShipFlow();
            float toDegPerInertia = (180.0f / (float)Math.PI) /  GetPitchInertia();

            towardBack = Math.Max((GetForwardFlapsTorque(0.0f, q, flow) + GetAftFlapsTorque(AftFlapFoldedAngle, q, flow)) * toDegPerInertia, 0.0f);
            towardBelly = Math.Max(-(GetForwardFlapsTorque(ForwardFlapFoldedAngle, q, flow) + GetAftFlapsTorque(0.0f, q, flow)) * toDegPerInertia, 0.0f);
        }


        private void SetFlapAccel(float pitchAccelDeg)
        {
            float q = mRigidBody.DynamicPressure;
            Vector3 flow = GetShipFlow();
            float aftOpen = GetAftFlapsTorque(0.0f, q, flow);

            if(q <= 0.0f || Math.Abs(aftOpen) < 1.0f)
            {
                SetFlapsTrim();
                return;
            }

            GetFlapAccelRange(out float towardBack, out float towardBelly);
            float forwardAngle = ForwardFlapSteerAngle;
            if(pitchAccelDeg > 0.0f && towardBack > 0.0f)
                forwardAngle = Lerp(ForwardFlapSteerAngle, 0.0f, Clamp(pitchAccelDeg / towardBack, 0.0f, 1.0f));
            if(pitchAccelDeg < 0.0f && towardBelly > 0.0f)
                forwardAngle = Lerp(ForwardFlapSteerAngle, ForwardFlapFoldedAngle, Clamp(-pitchAccelDeg / towardBelly, 0.0f, 1.0f));

            float wantedTorque = GetPitchInertia() * pitchAccelDeg * ((float)Math.PI / 180.0f);    
            float cosCubed = (wantedTorque - GetForwardFlapsTorque(forwardAngle, q, flow)) / aftOpen;

            float mostFolded = (float)Math.Pow(Math.Cos(AftFlapFoldedAngle * Math.PI / 180.0), 3.0);
            cosCubed = Clamp(cosCubed, mostFolded, 1.0f);

            float aftAngle = (float)Math.Acos(Math.Pow(cosCubed, 1.0 / 3.0)) * (180.0f / (float)Math.PI);

            SetForwardFlapAngle(forwardAngle);
            SetAftFlapAngle(aftAngle);
        }
        
        private void UpdateFlapHold(Vector3 targetNose, float targetRateDeg)
        {
            float w = FlapHoldFrequency;
            float pitchAccel = w * w * GetPitchErrorDeg(targetNose) + 2.0f * FlapHoldDamping * w * (targetRateDeg - GetPitchRateDeg());

            GetFlapAccelRange(out float towardBack, out float towardBelly);
            SetFlapAccel(Clamp(pitchAccel, -towardBelly, towardBack));
        }

        private static string GetAttitudeModeName(AttitudeMode mode)
        {
            switch (mode)
            {
                case AttitudeMode.RCS:          return "RCS";
                case AttitudeMode.RCSAndFlaps:  return "RCS + Flaps";
                case AttitudeMode.Flaps:        return "Flaps";
                case AttitudeMode.Engines:      return "Engines";
            }

            return "";
        }

        private void SetAttitudeMode(AttitudeMode mode)
        {
            mAttitudeMode = mode;

            if(mAttitudeModeText != null)
                mAttitudeModeText.Text = GetAttitudeModeName(mode);

            if(mode == AttitudeMode.Flaps && !mFlapsHaveControlLogged)
            {
                mFlapsHaveControlLogged = true;
                Toast.Console.LogInfo($"[Landing] Flaps have control at {GetRadialAltitude() / 1000.0f:F1}km");
            }        
        }
 
        private void UpdateAttitudeMode()
        {
            if(mAttitudeMode == AttitudeMode.Engines)
                return;

            GetFlapAccelRange(out float towardBack, out float towardBelly);
            float authority = Math.Min(towardBack, towardBelly);
            float above = 1.0f + FlapModeHysteresis;
            float below = 1.0f - FlapModeHysteresis;

            AttitudeMode mode = mAttitudeMode;
            if(mAttitudeMode == AttitudeMode.RCS && authority > FlapHelpAccel * above)
                mode = AttitudeMode.RCSAndFlaps;
            else if(mAttitudeMode == AttitudeMode.RCSAndFlaps && authority > RCSPitchAccel * above)
                mode = AttitudeMode.Flaps;
            else if(mAttitudeMode == AttitudeMode.RCSAndFlaps && authority < FlapHelpAccel * below)
                mode = AttitudeMode.RCS;    
            else if(mAttitudeMode == AttitudeMode.Flaps && authority < RCSPitchAccel * below)
                mode = AttitudeMode.RCSAndFlaps;  

            if(mode != mAttitudeMode)
                SetAttitudeMode(mode);      
        }

        private void UpdateAttitudeHold(Vector3 targetNose, float targetRateDeg)
        {
            UpdateAttitudeMode();

            switch (mAttitudeMode)
            {
                case AttitudeMode.RCS:
                    SetFlapsTrim();
                    UpdatePitchHold(targetNose, targetRateDeg);
                    break;
                case AttitudeMode.RCSAndFlaps:
                    UpdateFlapHold(targetNose, targetRateDeg);
                    UpdatePitchHold(targetNose, targetRateDeg);
                    break;    
                case AttitudeMode.Flaps:
                    UpdateFlapHold(targetNose, targetRateDeg);
                    break;  
            }
        }

        private void SetThrottle(float throttle01)
        {
            currentThrottle = Clamp(throttle01, 0f, 1f);
        }

        private void ApplyThrust(float dt)
        {
            if (!enginesActive || currentThrottle <= 0f)
                return;

            // Total thrust from all engines, applied at a single center point
            float totalThrust = MaxThrustNewtons * mLitEngineCount * currentThrottle;

            // Thrust direction from the ship's rotation + gimbal
            // Use engine 1's gimbal angle (all three are identical)
            Quaternion shipRot = mShipTransform.Rotation;
            Quaternion engineLocalRot = mRaptorSea1TC.Rotation;
            Quaternion engineWorldRot = Quaternion.Multiply(shipRot, engineLocalRot);
            Vector3 thrustDir = Vector3.Normalize(Vector3.Rotate(engineWorldRot, new Vector3(0.0f, 1.0f, 0.0f)));

            // Application point: center of the three engines in local space,
            // then transformed to world space
            Vector3 centerLocal = new Vector3(0.0f, mRaptorSea1TC.Translation.Y, 0.0f);
            Vector3 centerWorld = mShipTransform.Translation + Vector3.Rotate(shipRot, centerLocal);

            Vector3 impulse = thrustDir * totalThrust * dt;
            PhysicsEngine.ApplyLinearImpulseAtPoint(this.ID, impulse, centerWorld);
        }

        private void ApplyRCSPitch(float command, float dt)
        {
            command = Clamp(command, -1.0f, 1.0f);
            if(Math.Abs(command) < 0.0001f)
                return;

            Quaternion shipRot = mShipTransform.Rotation;
            Vector3 back = mShipTransform.WorldForward; 

            Vector3 noseWorld = mShipTransform.Translation + Vector3.Rotate(shipRot, new Vector3(0.0f, RCSNoseHeight, 0.0f));   
            Vector3 tailWorld = mShipTransform.Translation + Vector3.Rotate(shipRot, new Vector3(0.0f, RCSTailHeight, 0.0f));   

            Vector3 impulse = back * (command * RCSThrustNewtons * dt);

            PhysicsEngine.ApplyLinearImpulseAtPoint(this.ID, impulse, noseWorld);
            PhysicsEngine.ApplyLinearImpulseAtPoint(this.ID, impulse * -1.0f, tailWorld);
        }

        private void StartRCSPulse(float direction, float duration)
        {
            mRCSPulseCommand = direction > 0.0f ? 1.0f : -1.0f;
            mRCSPulseLeft = Clamp(duration, RCSMinPulseTime, RCSMaxPulseTime);
        }

        private void ApplyRCSPulse(float dt)
        {
            mRCSFiredThisFrame = false;
            if (mRCSPulseLeft <= 0.0f || dt <= 0.0f)
                return;

            float fired = Math.Min(mRCSPulseLeft, dt);
            ApplyRCSPitch(mRCSPulseCommand * (fired / dt), dt);
            mRCSFiredThisFrame = true;

            mRCSPulseLeft -= fired;
            if (mRCSPulseLeft <= 0.0f)
            {
                mRCSPulseLeft = 0.0f;
                mRCSNextPulseTime = GetTime() + RCSMinPulseGap;
            }
        }

        private float GetPitchErrorDeg(Vector3 targetNose)
        {
            Vector3 right = Vector3.Normalize(mShipTransform.WorldRight);
            Vector3 nose = Vector3.Normalize(mShipTransform.WorldUp);

            Vector3 inPlane = targetNose - right * Vector3.Dot(targetNose, right);
            if(Vector3.Length(inPlane) < 0.0001f)
                return 0.0f;

            inPlane = Vector3.Normalize(inPlane);

            float sinAngle = Vector3.Dot(Vector3.Cross(nose, inPlane), right);
            float cosAngle = Vector3.Dot(nose, inPlane);    

            return (float)Math.Atan2(sinAngle, cosAngle) * (180.0f / (float)Math.PI);
        }

        private float GetPitchRateDeg()
        {
            Vector3 right = Vector3.Normalize(mShipTransform.WorldRight);
            return Vector3.Dot(mRigidBody.AngularVelocity, right) * (180.0f /  (float)Math.PI);
        }

        private Vector3 GetProgradeDirection()
        {
            return Vector3.Normalize(mRigidBody.LinearVelocity);            
        }

        private float GetVelocityTurnRateDeg()
        {
            Vector3 r = mShipTransform.Translation - Planet.Translation;
            float rLength = Vector3.Length(r);
            Vector3 v = mRigidBody.LinearVelocity;
            float vLengthSq = Vector3.Dot(v, v);

            if(rLength < 1.0f || vLengthSq < 1.0f)
                return 0.0f;

            float gravityMag = (float)(Planet.GravitationalParameter / ((double)rLength * rLength));    
            Vector3 gravity = r * (-gravityMag / rLength);

            float mass = mRigidBody.Mass;
            Vector3 liftAcceleration = mass > 0.0f ? mRigidBody.LiftForce / mass : new Vector3(0.0f);
            Vector3 turn = Vector3.Cross(v, gravity + liftAcceleration) / vLengthSq;

            return Vector3.Dot(turn, Vector3.Normalize(mShipTransform.WorldRight)) * (180.0f /  (float)Math.PI);
        }

        private float GetPeriapsisAltitude()
        {
            return (float)Planet.GetPeriapsisAltitude(mShipTransform.Translation, mRigidBody.LinearVelocity);
        }

        private void UpdateOrbit()
        {
            UpdatePitchHold(GetProgradeDirection(), GetVelocityTurnRateDeg());
        }

        private float GetNoseUpPitchSign()
        {
            return Vector3.Dot(mShipTransform.WorldForward, GetRadialUp()) >= 0.0f ? 1.0f : -1.0f;
        }

        private bool IsPitchAligned(Vector3 targetNose, float targetRateDeg)
        {
            return Math.Abs(GetPitchErrorDeg(targetNose)) <= PitchAlignTolerance && Math.Abs(GetPitchRateDeg() - targetRateDeg) <= PitchAlignRateTolerance;
        }

        private Vector3 HoldRetrograde()
        {
            Vector3 retrograde = GetProgradeDirection() * -1.0f;
            UpdatePitchHold(retrograde, GetVelocityTurnRateDeg(), mDeorbitPitchSign);
            return retrograde;
        }

        private void UpdateDeorbitAlign()
        {
            Vector3 retrograde = HoldRetrograde();

            if(IsPitchAligned(retrograde, GetVelocityTurnRateDeg()))
                TransitionTo(LandingState.DeorbitChill);
        }

        private void UpdateDeorbitChill()
        {
            Vector3 retrograde = HoldRetrograde();

            if(GetTime() - mChillStartTime < EngineChillTime)
                return;

            if(Math.Abs(GetPitchErrorDeg(retrograde)) > PitchAlignTolerance)
                return;    // drifted out of tolerance: wait for the hold to bring it back

            TransitionTo(LandingState.DeorbitBurn);
        }

        private void UpdateDeorbitBurn()
        {
            HoldRetrograde();

            float periapsisAltitude = GetPeriapsisAltitude();
            float remaining = periapsisAltitude - TargetPeriapsisAltitude;

            if(remaining <= 0.0f)
            {
                SetEngineActive(false);
                SetThrottle(0.0f);
                mDeorbitBurnEndTime = GetTime();

                float deltaV = mDeorbitBurnStartSpeed - Vector3.Length(mRigidBody.LinearVelocity);

                TransitionTo(LandingState.ReentryAlign);

                Toast.Console.LogInfo($"[Landing] Deorbit burn complete: periapsis={periapsisAltitude / 1000.0f:F2}km burn={GetTime() - mDeorbitBurnStartTime:F2}s dv={deltaV:F2}m/s");
                return;
            }

            float minFraction = MinEngineThrottle / Math.Max(DeorbitThrottle, 0.001f);
            float taper = Clamp(remaining / Math.Max(DeorbitTaperAltitude, 1.0f), minFraction, 1.0f);
            SetThrottle(DeorbitThrottle * taper);
        }

        private Vector3 GetAwayFromPlanetAcrossVelocity()
        {
            Vector3 velocityDir = GetProgradeDirection();
            Vector3 radialUp = GetRadialUp();
            Vector3 across = radialUp - velocityDir * Vector3.Dot(radialUp, velocityDir);

            if(Vector3.Length(across) < 0.0001f)
                return radialUp;

            return Vector3.Normalize(across);    
        }

        private float GetBellyIntoFlowSide()
        {
            Vector3 right = Vector3.Normalize(mShipTransform.WorldRight);
            Vector3 backIfNoseAway = Vector3.Cross(right, GetAwayFromPlanetAcrossVelocity());
            return Vector3.Dot(backIfNoseAway, GetProgradeDirection()) < 0.0f ? 1.0f : -1.0f;
        }

        private Vector3 GetEntryNoseDirection()
        {
            float angleOfAttack = EntryAngleOfAttack * ((float)Math.PI / 180.0f);
            return GetProgradeDirection() * (float)Math.Cos(angleOfAttack) + GetAwayFromPlanetAcrossVelocity() * ((float)Math.Sin(angleOfAttack) * mEntryNoseSide);
        }

        private Vector3 HoldEntryAttitude()
        {
            Vector3 nose = GetEntryNoseDirection();
            UpdateAttitudeHold(nose, GetVelocityTurnRateDeg());

            mRigidBody.LiftToDragRatio = GetEntryLiftToDrag();

            return nose;            
        }

        private float GetEntryLiftToDrag()
        {
            float angleOfAttack = Clamp(EntryAngleOfAttack, 10.0f, 170.0f) * ((float)Math.PI / 180.0f);
            return (float)(Math.Cos(angleOfAttack) / Math.Sin(angleOfAttack)) * mEntryNoseSide;
        }

        private void UpdateReentryAlign()
        {
            Vector3 nose = HoldEntryAttitude();

            if(IsPitchAligned(nose, GetVelocityTurnRateDeg()))
                TransitionTo(LandingState.Coast);
        }

        private void UpdateCoast()
        {
            HoldEntryAttitude();

            if(GetRadialAltitude() <= EntryInterfaceAltitude)
                TransitionTo(LandingState.ReentryInterface);
        }

        private void UpdateReentryInterface(float laserBlend)
        {
            HoldEntryAttitude();   

            if (laserBlend >= 1.0f)
                TransitionTo(LandingState.BellyFlopFreeFall); 
        }     

        private float GetPitchTargetRate(float errorDeg)
        {
            float outside = Math.Abs(errorDeg) - PitchHoldDeadband;
            if(outside <= 0.0f)
                return 0.0f;

            float duty = RCSMaxPulseTime / Math.Max(RCSMaxPulseTime + RCSMinPulseGap, 0.001f);  
            float brakeAccel = RCSPitchAccel * duty * PitchBrakeMargin;
            float rate = Math.Min(MaxPitchRate, (float)Math.Sqrt(2.0f * brakeAccel * outside));   

            return errorDeg > 0.0f ? rate : -rate;
        }

        private void UpdatePitchHold(Vector3 targetNose, float targetRateDeg = 0.0f, float turnDirection = 0.0f)
        {
            if (mRCSPulseLeft > 0.0f || GetTime() < mRCSNextPulseTime)
                return;  

            float errorDeg = CommitTurnDirection(GetPitchErrorDeg(targetNose), turnDirection); 
            float wantedRate = targetRateDeg + GetPitchTargetRate(errorDeg);
            float rateError = wantedRate - GetPitchRateDeg();

            if(Math.Abs(rateError) < PitchRateDeadband)
                return;

            StartRCSPulse(rateError, Math.Abs(rateError) / Math.Max(RCSPitchAccel, 0.001f));
        }
 
        private float CommitTurnDirection(float errorDeg, float direction)
         
        {
            if(direction == 0.0f || Math.Abs(errorDeg) <= 135.0f || errorDeg * direction > 0.0f)
                return errorDeg;

            return errorDeg + (direction > 0.0f ? 360.0f : -360.0f);    
        }

        private void UpdateRCSEffects()
        {
            bool positiveLit = mRCSFiredThisFrame && mRCSPulseCommand > 0.0f;
            bool negativeLit = mRCSFiredThisFrame && mRCSPulseCommand < 0.0f;

            mRCSNoseBelly.Emitting = positiveLit;
            mRCSTailBack.Emitting = positiveLit;
            mRCSNoseBack.Emitting = negativeLit;
            mRCSTailBelly.Emitting = negativeLit;
        }

        private float GetAngularVelocityPitch(float currentPitch, float dt)
        {
            if (dt <= 0.0001f)
                return smoothedAngVel;

            float raw = (currentPitch - lastPitch) / dt;
            lastPitch = currentPitch;

            smoothedAngVel = smoothedAngVel * 0.7f + raw * 0.3f;
            return smoothedAngVel;
        }

        private float GetTime()
        {
            return elapsedTime;
        }

        private void UpdateEngineRamp()
        {
            if (!enginesActive || mIgnitionTime < 0.0f)
                return;

            float t = Clamp((GetTime() - mIgnitionTime) / IgnitionRampTime, 0.0f, 1.0f);

            float lifeTime = Lerp(IgnitionLifeTimeStart, mFullLifeTime, t);
            float intensity = Lerp(IgnitionIntensityStart, mFullStartIntensity, t);

            // Density: fewer particles early. Guard against ever reaching 0
            float spawnDelay = Lerp(mFullSpawnDelay * IgnitionSpawnDelayMult, mFullSpawnDelay, t);
            spawnDelay = Math.Max(spawnDelay, 0.00001f);

            ApplyPlumeSettings(lifeTime, spawnDelay, intensity);
        }
        
        private void UpdateRaptorSound(float dt)
        {
        	if(mRaptorSound == null)
        		return;
        		
        	float target = enginesActive ? Lerp(RaptorSoundMinVolume, 1.0f, currentThrottle) : 0.0f;
        	
        	float blend = 1.0f - (float)Math.Exp(-dt / Math.Max(RaptorSoundResponse, 0.001f));
        	mRaptorSoundLevel += (target - mRaptorSoundLevel) * blend;
        	
        	if(enginesActive && !mRaptorSound.IsPlaying)
        		mRaptorSound.Play();
        		
        	if(!enginesActive && mRaptorSoundLevel < 0.001f)
        	{
        		if(mRaptorSound.IsPlaying)
        			mRaptorSound.Stop();
        			
        		mRaptorSoundLevel = 0.0f;
        		return;
        	}
        	
        	mRaptorSound.Volume = mRaptorSoundLevel;
        	mRaptorSound.Pitch = Lerp(RaptorSoundMinPitch, RaptorSoundMaxPitch, currentThrottle);
        }

        private void ApplyPlumeSettings(float lifeTime, float spawnDelay, float intensity)
        {
            mRS1Particles.MaxLifeTime = lifeTime;
            mRS2Particles.MaxLifeTime = lifeTime;
            mRS3Particles.MaxLifeTime = lifeTime;

            mRS1Particles.SpawnDelay = spawnDelay;
            mRS2Particles.SpawnDelay = spawnDelay;
            mRS3Particles.SpawnDelay = spawnDelay;

            mRS1Particles.StartIntensity = intensity;
            mRS2Particles.StartIntensity = intensity;
            mRS3Particles.StartIntensity = intensity;
        }

        private void UpdateGroundDust(float altitude)
        {
            float exhaustSpeed = Math.Abs(mRS1Particles.Velocity.Y);
            float plumeReach = exhaustSpeed * mFullLifeTime * DustPlumeReachMargin;

            if (!enginesActive)
            {
                mDustParticles.Emitting = false;
                return;
            }

            Quaternion shipRot = mShipTransform.Rotation;
            Quaternion engineLocalRot = mRaptorSea1TC.Rotation;
            Quaternion engineWorldRot = Quaternion.Multiply(shipRot, engineLocalRot);

            Vector3 plumeDir = Vector3.Normalize(Vector3.Rotate(engineWorldRot, new Vector3(0.0f, -1.0f, 0.0f)));
            Vector3 radialUp = GetRadialUp();

            float alignment = -(plumeDir.X * radialUp.X + plumeDir.Y * radialUp.Y + plumeDir.Z * radialUp.Z);

            if (alignment < 0.1f)
            {
                // Plume horizontal or firing upward: no ground interaction.
                mDustParticles.Emitting = false;
                return;
            }

            float distanceToGround = altitude / alignment;

            Vector3 plumeDirShipLocal = Vector3.Rotate(engineLocalRot, new Vector3(0f, -1f, 0f));
            Vector3 engineLocalPos = mRaptorSea1TC.Translation;

            mDustTransform.Translation = engineLocalPos + plumeDirShipLocal * distanceToGround;

            if (distanceToGround > plumeReach)
            {
                mDustParticles.Emitting = false;
                return;
            }

            float overlap = Clamp(1.0f - (distanceToGround / plumeReach), 0f, 1f);
            overlap = overlap * overlap;

            float intensity = overlap;

            mDustParticles.Emitting = true;

            mDustParticles.SpawnDelay = Lerp(DustSpawnDelayFar, DustSpawnDelayNear, intensity);
            mDustParticles.Velocity = new Vector3(Lerp(DustOutwardFar, DustOutwardNear, intensity), Lerp(DustUpwardFar, DustUpwardNear, intensity), 0f);
        }

        private void UpdateVents(float altitude) 
        {
            UpdateVentLook();

            // Seconds since touchdown, or -1 while still airborne.
            float sinceLanded = (mLandedTime >= 0f) ? (GetTime() - mLandedTime) : -1f;

            // Aft vents: belly-flop and gimbal prep only
            // Off the moment FlipInitiate begins, since that's engine ignition.
            bool aftVenting = landingState == LandingState.DeorbitChill || altitude <= AftVentStartAltitude && (landingState == LandingState.BellyFlopFreeFall || landingState == LandingState.FinalApproach || landingState == LandingState.FlipPrepare);

            mAftVent1.Emitting = aftVenting;
            mAftVent2.Emitting = aftVenting;

            bool bellyFlop = landingState == LandingState.BellyFlopFreeFall || landingState == LandingState.FinalApproach;
            bool commonVenting = bellyFlop || (landingState == LandingState.Landed && sinceLanded < CommonDomeVentPostLandingTime);

            mCommonDomeVent1.Emitting = commonVenting;
            mCommonDomeVent2.Emitting = commonVenting;

            // Header vents: start at touchdown, run for a fixed duration
            bool headerVenting = landingState == LandingState.Landed && sinceLanded < HeaderVentDuration;

            mHeaderVent1.Emitting = headerVenting;
            mHeaderVent2.Emitting = headerVenting;
        }

        private void SetVentLook(float lifeTime, float spawnDelay, float growRate)
        {
            foreach (ParticlesComponent vent in mVents)
            {
                vent.MaxLifeTime = lifeTime;
                vent.SpawnDelay = Math.Max(spawnDelay, 0.00001f);
                vent.GrowRate = growRate;
            }
        }

        private void SetVentMedium(bool vacuum)
        {
            for (int i = 0; i < mVents.Length; i++)
            {
                mVents[i].InheritVelocityScale = vacuum ? 1.0f : mVentInheritScale[i];
                mVents[i].Drag = vacuum ? 0.0f : mVentDrag[i];
                mVents[i].TurbulenceStrength = vacuum ? 0.0f : mVentTurbulence[i];
                mVents[i].DirectionalJitter = vacuum ? VentVacuumDirectionalJitter : mVentDirectionalJitter[i];
            }
        }

        private void UpdateVentLook()
        {
            if(IsInSpace())
            {
                SetVentMedium(true);
                SetVentLook(VentVacuumLifeTime, VentVacuumSpawnDelay, VentVacuumGrowRate);
                return;
            }

            SetVentMedium(false);

            float speed = Math.Max(Vector3.Length(mRigidBody.LinearVelocity), 0.001f);

            float spawnDelay = Math.Min(VentLandedSpawnDelay, VentFastSpawnDelay * VentFastSpeed / speed);

            float lifeTime = Math.Min(VentLandedLifeTime, VentFastLifeTime * (float)Math.Sqrt(VentFastSpeed / speed));

            float padFraction = Clamp((lifeTime - VentFastLifeTime) / Math.Max(VentLandedLifeTime - VentFastLifeTime, 0.001f), 0.0f, 1.0f);
            float growRate = VentFastGrowRate + (VentLandedGrowRate - VentFastGrowRate) * padFraction;

            SetVentLook(lifeTime, spawnDelay, growRate);
        }
        
        private void UpdateCargo()
        {
        	if(mCargoState == CargoState.LoadingCargo && mMesh.IsAnimationComplete("UnloadCargo"))
        	{
        		bool roversOutside = mUnloadingSequence == UnloadingStep.Done;
        		mCargoState = roversOutside ? CargoState.UnloadedCargo : CargoState.None;
        	}
        	
        	switch (mUnloadingSequence)
            {
                case UnloadingStep.AnimationPlaying:
                    if (mMesh.IsAnimationComplete("UnloadCargo"))
                    {
                        mCargoOneTC.TranslationSpeed = CargoTranslationSpeed;
                        mCargoTwoTC.TranslationSpeed = CargoTranslationSpeed;
                        Vector3 forwardR1 = mCargoOneTC.WorldRight;
                        Vector3 forwardR2 = mCargoTwoTC.WorldRight;
                        Vector3 currentR1 = mCargoOneTC.Translation;
                        Vector3 currentR2 = mCargoTwoTC.Translation;
                        mCargoOneTC.SetTargetTranslation(currentR1 + forwardR1 * RampApproachDistance);
                        mCargoTwoTC.SetTargetTranslation(currentR2 + forwardR2 * RampApproachDistance);
                        mUnloadingSequence = UnloadingStep.ToRamp;
                    }
                    break;

                case UnloadingStep.ToRamp:
                    if (mCargoOneTC.HasReachedTargetTranslation() && mCargoTwoTC.HasReachedTargetTranslation())
                    {
                        mCargoOneTC.AngularSpeed = CargoRotationSpeed;
                        mCargoTwoTC.AngularSpeed = CargoRotationSpeed;
                        mCargoOneTC.SetTargetRotationDelta(0.0f, 0.0f, -SlopeAngle);
                        mCargoTwoTC.SetTargetRotationDelta(0.0f, 0.0f, -SlopeAngle);
                        mUnloadingSequence = UnloadingStep.RotateDown;
                    }
                    break;

                case UnloadingStep.RotateDown:
                    if (mCargoOneTC.HasReachedTargetRotation(0.01f) && mCargoTwoTC.HasReachedTargetRotation(0.01f))
                    {
                        Vector3 slopeDirR1 = mCargoOneTC.WorldRight;
                        Vector3 slopeDirR2 = mCargoTwoTC.WorldRight;
                        Vector3 currentR1 = mCargoOneTC.Translation;
                        Vector3 currentR2 = mCargoTwoTC.Translation;
                        mCargoOneTC.SetTargetTranslation(currentR1 + slopeDirR1 * SlopeDistance);
                        mCargoTwoTC.SetTargetTranslation(currentR2 + slopeDirR2 * SlopeDistance);
                        mUnloadingSequence = UnloadingStep.DownSlope;
                    }
                    break;

                case UnloadingStep.DownSlope:
                    if (mCargoOneTC.HasReachedTargetTranslation() && mCargoTwoTC.HasReachedTargetTranslation())
                    {
                        mCargoOneTC.SetTargetRotationDelta(0.0f, 0.0f, +SlopeAngle);
                        mCargoTwoTC.SetTargetRotationDelta(0.0f, 0.0f, +SlopeAngle);
                        mUnloadingSequence = UnloadingStep.RotateUp;
                    }
                    break;

                case UnloadingStep.RotateUp:
                    if (mCargoOneTC.HasReachedTargetRotation(0.01f) && mCargoTwoTC.HasReachedTargetRotation(0.01f))
                    {
                        Vector3 forwardR1 = mCargoOneTC.WorldRight;   // now level, forward is horizontal again
                        Vector3 forwardR2 = mCargoTwoTC.WorldRight;
                        Vector3 currentR1 = mCargoOneTC.Translation;
                        Vector3 currentR2 = mCargoTwoTC.Translation;
                        mCargoOneTC.SetTargetTranslation(currentR1 + forwardR1 * ClearDistance);
                        mCargoTwoTC.SetTargetTranslation(currentR2 + forwardR2 * ClearDistance);
                        mUnloadingSequence = UnloadingStep.Clear;
                    }
                    break;

                case UnloadingStep.Clear:
                    if (!mCargoOneTC.IsTranslating() && !mCargoTwoTC.IsTranslating())
                    {
                        mCargoOne.Unparent();
                        mCargoTwo.Unparent();
                        mCargoOneMC.IsActive = true;   // now accepts MoveTo
                        mCargoTwoMC.IsActive = true;   // now accepts MoveTo
                        mUnloadingSequence = UnloadingStep.Done;
                        mCargoState = CargoState.UnloadedCargo;
                    }
                    break;
            }
        }
        
        private void UpdateCargoButtons()
        {
        	if(landingState != LandingState.Landed)
        	{
        		mUnloadCargoButtonComponent.Visible = false;
        		mLoadCargoButtonComponent.Visible = false;
        		
        		return;
        	}
        	
        	bool showUnload	= mCargoState == CargoState.None || mCargoState == CargoState.UnloadingCargo;
        	
        	mUnloadCargoButtonComponent.Visible = showUnload;
        	mLoadCargoButtonComponent.Visible = !showUnload;
        	
        	mUnloadCargoButtonComponent.Toggled = mCargoState == CargoState.UnloadingCargo;
        	mLoadCargoButtonComponent.Toggled = mCargoState == CargoState.LoadingCargo;
        }

        private void UpdateFlightButtons()
        {
            if (mBeginDescentButtonComponent != null)
                mBeginDescentButtonComponent.Visible = landingState == LandingState.Orbit;
        }
        
        private bool GoNoGoForDeorbit()
        {
			return true;        	
        }
        
        public void RequestDeorbit() 
        { 
            if (landingState != LandingState.Orbit)
            {
                Toast.Console.LogWarning($"[Landing] Deorbit requested in {landingState}, ignored: only possible from orbit");
                return;
            }

            if (!GoNoGoForDeorbit())
            {
                Toast.Console.LogInfo("[Landing] Deorbit: No-Go");
                return;
            }

            TransitionTo(LandingState.DeorbitAlign);
        }
        
        public void OnUnloadCargoPressed()
        {
        	if(mCargoState == CargoState.None)
        	{
				mMesh.PlayAnimation("UnloadCargo");
				mCargoState = CargoState.UnloadingCargo;
				mUnloadingSequence = UnloadingStep.AnimationPlaying; 
				return;
        	}
        	
			if(mCargoState == CargoState.UnloadingCargo && mUnloadingSequence == UnloadingStep.AnimationPlaying)
			{
				mMesh.PlayReverseAnimation("UnloadCargo");
				mCargoState = CargoState.LoadingCargo;
				mUnloadingSequence = UnloadingStep.Idle; 
			}
        }
        
        public void OnLoadCargoPressed()
        {
        	if(mCargoState == CargoState.UnloadedCargo)
        	{
				mMesh.PlayReverseAnimation("UnloadCargo");
				mCargoState = CargoState.LoadingCargo;
				return;
			}
			
			bool rampStillMoving = !mMesh.IsAnimationComplete("UnloadCargo");
			
			if(mCargoState == CargoState.LoadingCargo && mUnloadingSequence ==  UnloadingStep.Idle && rampStillMoving)
			{
				mMesh.PlayAnimation("UnloadCargo");
				mCargoState = CargoState.UnloadingCargo;
				mUnloadingSequence = UnloadingStep.AnimationPlaying;   
			}
        }
    }
}
