#include "tpch.h"
#include "PhysicsEngine.h"

#include "Toast/Renderer/MeshFactory.h"
#include "Toast/Renderer/RendererDebug.h"

#include "Toast/Utils/PerlinNoise.h"

#include "Toast/Renderer/TerrainSampler.h"

namespace Toast {

	PhysicsEngine::PhysicsEngine()
	{
		mScene = nullptr;
	}

	void PhysicsEngine::Initialize(Scene* scene)
	{
		mScene = scene;

		mGuideMesh = MeshFactory::CreateCube(1.0f, { 1.0, 0.0, 1.0 });
	}

	void PhysicsEngine::Update(double ts)
	{
		float frameTime = (float)ts;
		if (frameTime <= 0.0f)
			return;

		float maxStep = 1.0f / (float)mSettings.FPSTarget;
		int steps = (int)std::ceil(frameTime / maxStep);
		float stepTime = frameTime / (float)steps;

		for (int s = 0; s < steps; ++s)
			Step(stepTime);
	}

	double PhysicsEngine::GetAltitudeSimple(const Vector3& worldPos)
	{
		Planet& planet = *mScene->GetPlanet();
		Vector3 worldTranslation = mScene->GetMainCamera()->GetWorldTranslation();

		Vector3 planetCenter = Vector3(planet.GetTranslation()) + worldTranslation;
		double dist = (worldPos - planetCenter).Length();

		return dist - (planet.GetRadius() + planet.GetMinHeight());
	}

	double PhysicsEngine::GetAltitude(Entity& entity, bool ignoreWorldTranslation)
	{
		Vector3 worldTranslation = mScene->GetMainCamera()->GetWorldTranslation();

		TransformComponent& tc = entity.GetComponent<TransformComponent>();

		double radialDist;
		Vector3 normal;

		if (ignoreWorldTranslation)
			return GetAltitudeAtWorldPos(Vector3(tc.Translation), radialDist, normal);
		else
			return GetAltitudeAtWorldPos(Vector3(tc.Translation) + worldTranslation, radialDist, normal);
	}

	double PhysicsEngine::GetAltitudeAtWorldPos(const Vector3& worldPos, double& outRadialDist, Vector3& outGroundNormal)
	{
		Planet& planet = *mScene->GetPlanet();
		Vector3 worldTranslation = mScene->GetMainCamera()->GetWorldTranslation();

		// Planet center and true radial distance
		Vector3 planetCenterCR = Vector3(planet.GetTranslation()) + worldTranslation;

		Vector3 pLocal = worldPos - planetCenterCR;

		double r = pLocal.Length();
		if (r > 0.0)
			outGroundNormal = pLocal / r;   // normalized radial normal
		else
			outGroundNormal = Vector3(0.0, 1.0, 0.0); // fallback, shouldn't really happen

		outRadialDist = r;
		
		Vector3 nWS = Vector3::Normalize(pLocal);

		Vector3 basisLonEast = planet.GetBasisLonEast();   // same as BasisLonEast in PlanetFrame
		Vector3 basisSpinUp = planet.GetBasisSpinUp();    // same as BasisSpinUp
		Vector3 basisLonNorth = planet.GetBasisLonNorth();  // same as BasisLonNorth

		double vx = Vector3::Dot(nWS, basisLonEast);
		double vy = Vector3::Dot(nWS, basisSpinUp);
		double vz = Vector3::Dot(nWS, basisLonNorth);

		Vector3 vPlanet = Vector3(vx, vy, vz);

		DirectX::XMVECTOR camPS = GetCameraPlanetSpace();
		double height = SampleHeightFromDir(planet.GetTerrainCubeData(), vPlanet);
		height += planet.GetHeightDetailsAtDir(vPlanet, camPS);

		double altitude = pLocal.Length() - (planet.GetRadius() + height);

		return altitude;
	}

	double PhysicsEngine::GetRadialAltitudeAtWorldPos(const Vector3& worldPos)
	{
		Planet& planet = *mScene->GetPlanet();
		Vector3 worldTranslation = mScene->GetMainCamera()->GetWorldTranslation();

		Vector3 planetCenterCR = Vector3(planet.GetTranslation()) + worldTranslation;
		double dist = (worldPos - planetCenterCR).Length();

		return dist - planet.GetRadius();
	}

	double PhysicsEngine::GetAltitudeBoxCollider(Entity& entity)
	{
		Vector3 lowestPointWorld = FindLowestBoxCornerWorld(entity);

		double radialDist;
		Vector3 groundNormal;
		return GetAltitudeAtWorldPos(lowestPointWorld, radialDist, groundNormal);
	}

	double PhysicsEngine::GetRadialAltitudeBoxCollider(Entity& entity)
	{
		Vector3 lowestPointWorld = FindLowestBoxCornerWorld(entity);
		return GetRadialAltitudeAtWorldPos(lowestPointWorld);
	}

	Vector3 PhysicsEngine::FindLowestBoxCornerWorld(Entity& entity)
	{
		Vector3 worldTranslation = mScene->GetMainCamera()->GetWorldTranslation();

		BoxColliderComponent bcc;
		TransformComponent tc;

		tc = entity.GetComponent<TransformComponent>();
		bcc = entity.GetComponent<BoxColliderComponent>();
		ShapeBox* box = bcc.Collider.get();

		Planet& planet = *mScene->GetPlanet();
		Vector3 planetCenterCR = Vector3(planet.GetTranslation()) + worldTranslation;

		Vector3 lowestPointWorld = Vector3(DBL_MAX, DBL_MAX, DBL_MAX);
		for (const Vector3& cornerLocal : box->mPoints)
		{
			Vector3 cornerWorld = Matrix::TransformPointRowVector(cornerLocal, Matrix(tc.GetTransformWithoutScale()));
			cornerWorld = cornerWorld + worldTranslation;

			Vector3 d = cornerWorld - planetCenterCR;
			if (d.LengthSquared() < (lowestPointWorld - planetCenterCR).LengthSquared())
				lowestPointWorld = cornerWorld;
		}

		return lowestPointWorld;
	}

	double PhysicsEngine::GetAltitudeSphereCollider(Entity& entity)
	{
		SphereColliderComponent scc;

		scc = entity.GetComponent<SphereColliderComponent>();

		return 0.0; // TODO
	}

	double PhysicsEngine::GetAirDensity(double altitude)
	{
		Planet& planet = *mScene->GetPlanet();

		double ceiling = (double)planet.GetPhysicsAtmosphereCeiling();
		if (altitude > ceiling)
			return 0.0;

		double surfaceDensity = (double)planet.GetSurfaceAirDensity();
		if (altitude < 0.0)
			return surfaceDensity;

		double scaleHeight = (double)planet.GetPhysicsScaleHeight();
		return surfaceDensity * exp(-altitude / scaleHeight);
	}

	void PhysicsEngine::ApplyLinearImpulse(RigidBodyComponent& rbc, Vector3 impulse)
	{
		if (rbc.InvMass == 0.0)
			return;

		rbc.LinearVelocity += (impulse * rbc.InvMass);
	}

	void PhysicsEngine::ApplyImpulseAngular(RigidBodyComponent& rbc, Matrix invInertiaWorld, Vector3 impulse)
	{
		if (rbc.InvMass == 0.0)
			return;

		rbc.AngularVelocity += Matrix::MulMat3(invInertiaWorld, impulse);

		if (rbc.AngularVelocity.Length() > mSettings.MaxAngularVelocity)
			rbc.AngularVelocity = Vector3::Normalize(rbc.AngularVelocity) * mSettings.MaxAngularVelocity;
	}

	void PhysicsEngine::Step(float stepTime)
	{
		float subStepDeltaTime = stepTime / mSettings.StepsPerUpdate;

		UpdateMassProperties();

		auto view = mScene->mRegistry.view<RigidBodyComponent, TransformComponent>();
		for (auto entity : view)
		{
			Entity e = { entity, mScene };

			auto& entityTransform = e.GetComponent<TransformComponent>();
			auto& rbc = e.GetComponent<RigidBodyComponent>();


			for (int i = 0; i < mSettings.StepsPerUpdate; ++i)
			{
				ApplyGravity(e, subStepDeltaTime);
				double dragForce = ApplyAeroDrag(e, subStepDeltaTime);
				ApplyAeroLift(e, dragForce, subStepDeltaTime);

				IntegrateLinear(e, subStepDeltaTime);
				IntegrateAngular(e, subStepDeltaTime);

				if (rbc.AngularDamping > 0.0f)
					rbc.AngularVelocity *= std::max(0.0, 1.0 - rbc.AngularDamping * subStepDeltaTime);

				TerrainContactManifold manifold;
				if (CheckTerrainCollision(e, manifold))
					ResolveTerrainCollision(manifold, subStepDeltaTime);
			}
		}
	}

	void PhysicsEngine::ApplyLinearImpulseAtPoint(RigidBodyComponent& rbc, Vector3 impulse, Vector3 worldPoint, Vector3 comWorld, const Matrix& rotation)
	{
		if (rbc.InvMass == 0.0f)
			return; 

		// Linear part — same as before
		rbc.LinearVelocity += (impulse * rbc.InvMass);

		// Angular part — torque from offset
		// r = point of application - center of mass
		Vector3 r = worldPoint - comWorld;

		// angularImpulse = cross(r, impulse)
		Vector3 angImpulse;
		angImpulse.x = r.y * impulse.z - r.z * impulse.y;
		angImpulse.y = r.z * impulse.x - r.x * impulse.z;
		angImpulse.z = r.x * impulse.y - r.y * impulse.x;

		Matrix invInertiaWorld = rotation.Transpose() * rbc.InvInertiaTensor * rotation;

		rbc.AngularVelocity += Matrix::MulMat3(invInertiaWorld, angImpulse);
	}

	DirectX::XMVECTOR PhysicsEngine::GetCameraPlanetSpace() const
	{
		if (!mScene || !mScene->GetMainCamera())
			return DirectX::XMVectorZero();

		Planet& planet = *mScene->GetPlanet();

		Vector3 worldTranslation = mScene->GetMainCamera()->GetWorldTranslation();

		// Camera is at world origin (0,0,0) due to floating-origin scheme.
		// Planet center in world space = planet.GetTranslation() + worldTranslation.
		Vector3 cameraWorldPos(0.0, 0.0, 0.0);
		Vector3 planetCenterWS = Vector3(planet.GetTranslation()) + worldTranslation;

		Vector3 camFromPlanet = cameraWorldPos - planetCenterWS;

		// Apply inverse planet rotation to get planet-space coordinates,
		// matching what the renderer computes.
		Vector3 camPlanetLocal = Vector3::Rotate(camFromPlanet, planet.GetInvRotation());

		return DirectX::XMVectorSet((float)camPlanetLocal.x, (float)camPlanetLocal.y, (float)camPlanetLocal.z, 0.0f);
	}

	void PhysicsEngine::ApplyGravity(Entity& entity, double ts)
	{
		Vector3 worldTranslation = mScene->GetMainCamera()->GetWorldTranslation();
		double surfaceGravity = (double)mScene->GetPlanet()->GetGravityConstant();
		double planetRadius = mScene->GetPlanet()->GetRadius();
		Vector3 planetPos = Vector3(mScene->GetPlanet()->GetTranslation()) + worldTranslation;

		RigidBodyComponent& rbc = entity.GetComponent<RigidBodyComponent>();
		TransformComponent& tc = entity.GetComponent<TransformComponent>();

		Vector3 objectPos = Vector3(tc.Translation) + worldTranslation;

		Vector3 toPlanet = planetPos - objectPos;
		double distance = toPlanet.Length();
		if (distance < 1.0)
			return;

		double radiusRatio = planetRadius / distance;
		double gravity = surfaceGravity * radiusRatio * radiusRatio;

		Vector3 gravityImpulse = Vector3::Normalize(toPlanet) * gravity * (1.0 / rbc.InvMass) * ts;

		ApplyLinearImpulse(rbc, gravityImpulse);
	}

	double PhysicsEngine::ApplyAeroDrag(Entity& entity, double ts)
	{
		Vector3 worldTranslation = mScene->GetMainCamera()->GetWorldTranslation();

		auto& rbc = entity.GetComponent<RigidBodyComponent>();
		auto& tc = entity.GetComponent<TransformComponent>();

		rbc.DynamicPressure = 0.0;

		if (rbc.InvMass == 0.0 || rbc.DragCoefficient == 0.0f)
			return 0.0;

		rbc.DebugDragForce = { 0.0, 0.0, 0.0 };
		rbc.DebugAirDensity = 0.0;
		rbc.DebugEffectiveCrossSection = 0.0;
		rbc.DebugAltitude = 0.0;

		Vector3 velocity = rbc.LinearVelocity;
		double speed = velocity.Length();
		
		if (speed < 1e-6)
			return 0.0;

		Vector3 objectPosWorld = Vector3(tc.Translation) + worldTranslation;
		double altitude = GetAltitudeSimple(objectPosWorld);
		double airDensity = GetAirDensity(altitude);


		if (airDensity <= 0.0)
			return 0.0;

		rbc.DynamicPressure = 0.5 * airDensity * speed * speed;

		// Object's local up axis in world space
		Quaternion q = tc.GetTotalRotationQuaternion();
		Vector3 localUp = { 0.0, 1.0, 0.0 };

		// TODO move into the Quaternion Class
		Quaternion vQuat(localUp.x, localUp.y, localUp.z, 0.0);
		Quaternion rotated = q * vQuat * q.Conjugate();
		Vector3 worldAxis = Vector3(rotated.x, rotated.y, rotated.z);

		Vector3 velocityDir = velocity / speed;
		double cosTheta = std::abs(Vector3::Dot(worldAxis, velocityDir));
		cosTheta = std::min(cosTheta, 1.0);  // prevent floating point overshoot
		double sinTheta = std::sqrt(1.0 - cosTheta * cosTheta);

		double effectiveArea = (double)rbc.CrossSectionMin * cosTheta + (double)rbc.CrossSectionMax * sinTheta;

		// F = 0.5 * rho * v^2 * Cd * A
		double dragForceMag = 0.5 * airDensity * speed * speed * (double)rbc.DragCoefficient * effectiveArea;

		double dragImpulseMag = dragForceMag * ts;
		double maxImpulse = speed * (1.0 / rbc.InvMass);
		if (dragImpulseMag > maxImpulse)
			dragImpulseMag = maxImpulse;

		Vector3 dragImpulse = velocityDir * (-dragImpulseMag);
		ApplyLinearImpulse(rbc, dragImpulse);

		// Temp Debugs!
		rbc.DebugDragForce = velocityDir * (-dragImpulseMag);
		rbc.DebugAirDensity = airDensity;
		rbc.DebugEffectiveCrossSection = effectiveArea;
		rbc.DebugAltitude = altitude;

		return dragImpulseMag / ts;
	}

	void PhysicsEngine::ApplyAeroLift(Entity& entity, double dragForce, double ts)
	{
		auto& rbc = entity.GetComponent<RigidBodyComponent>();
		rbc.LiftForce = { 0.0, 0.0, 0.0 };

		if (rbc.InvMass == 0.0 || rbc.LiftToDragRatio == 0.0f || dragForce <= 0.0)
			return;

		double speed = rbc.LinearVelocity.Length();
		if (speed < 1e-6)
			return;

		auto& tc = entity.GetComponent<TransformComponent>();
		Vector3 worldTranslation = mScene->GetMainCamera()->GetWorldTranslation();
		Vector3 planetPos = Vector3(mScene->GetPlanet()->GetTranslation()) + worldTranslation;
		Vector3 objectPos = Vector3(tc.Translation) + worldTranslation;

		Vector3 velocityDir = rbc.LinearVelocity / speed;
		Vector3 up = Vector3::Normalize(objectPos - planetPos);

		Vector3 across = up - velocityDir * Vector3::Dot(up, velocityDir);
		double acrossLength = across.Length();
		if (acrossLength < 1e-3)
			return;

		Vector3 liftForce = across * (dragForce * (double)rbc.LiftToDragRatio / acrossLength);
		rbc.LiftForce = liftForce;

		ApplyLinearImpulse(rbc, liftForce * ts);
	}

	void PhysicsEngine::IntegrateLinear(Entity& entity, double ts)
	{
		RigidBodyComponent& rbc = entity.GetComponent<RigidBodyComponent>();
		TransformComponent& tc = entity.GetComponent<TransformComponent>();

		// Skip static entities
		if (rbc.InvMass == 0.0) 
			return;

		Vector3 deltaPos = rbc.LinearVelocity * (float)ts;

		tc.Translation = { tc.Translation.x + (float)deltaPos.x, tc.Translation.y + (float)deltaPos.y, tc.Translation.z + (float)deltaPos.z };
	}

	void PhysicsEngine::IntegrateAngular(Entity& entity, double ts)
	{
		auto& rbc = entity.GetComponent<RigidBodyComponent>();
		auto& tc = entity.GetComponent<TransformComponent>();

		// Static bodies don’t rotate
		if (rbc.InvMass == 0.0)
			return;

		Vector3 omega = rbc.AngularVelocity; // rad/s, world space
		double wLen = omega.Length();

		if (wLen < 1e-6)
			return;

		double maxW = mSettings.MaxAngularVelocity;
		if (wLen > maxW)
		{
			omega = omega * (maxW / wLen);
			wLen = maxW;
			rbc.AngularVelocity = omega;
		}

		double angle = wLen * ts;      // radians
		if (angle < 1e-6)
			return;

		Vector3 axis = omega / wLen;

		// Δq representing this small rotation (w, x, y, z)
		Quaternion deltaQ = Quaternion::FromAxisAngle(axis, angle);

		// Current orientation
		Quaternion q = tc.RotationQuaternion;

		// If angular velocity is in WORLD space, we left-multiply: new = Δq * q
		q = Quaternion::Normalize(deltaQ * q);

		tc.RotationQuaternion = { (float)q.x, (float)q.y, (float)q.z, (float)q.w };
	}

	bool PhysicsEngine::CheckTerrainCollision(Entity& entity, TerrainContactManifold& manifold)
	{
		Vector3 worldTranslation = mScene->GetMainCamera()->GetWorldTranslation();

		SphereColliderComponent* scc = nullptr;
		BoxColliderComponent* bcc = nullptr;

		auto& rbc = entity.GetComponent<RigidBodyComponent>();

		if(entity.HasComponent<SphereColliderComponent>())
			scc = &entity.GetComponent<SphereColliderComponent>();
		else if (entity.HasComponent<BoxColliderComponent>())
			bcc = &entity.GetComponent<BoxColliderComponent>();
		else
			return false;

		if (rbc.InvMass == 0.0)
			return false;

		auto& tc = entity.GetComponent<TransformComponent>();
		Vector3 centerWS = Vector3(tc.Translation) + worldTranslation;

		Vector3 groundNormal;
		double radialDist;
		double centerAlt = GetAltitudeAtWorldPos(centerWS, radialDist, groundNormal);

		double bottomAlt = 0.0;
		if(scc)
		{
			double radius = scc->Collider->mRadius;
			bottomAlt = centerAlt - radius;
		}
		else if(bcc)
		{
			// Simple, robust: approximate box by bounding sphere for the quick check
			// radius = half-diagonal of the box in local space
			const Bounds& b = bcc->Collider->GetBounds(); // add a getter if you don’t have one
			Vector3 half = (b.maxs - b.mins) * 0.5;
			double radius = std::sqrt(half.x * half.x + half.y * half.y + half.z * half.z);
			bottomAlt = centerAlt - radius;
		}

		if (bottomAlt > 0.0)
			return false;

		manifold.Entity = entity;
		manifold.Points.clear();

		return FindTerrainContactPoints(entity, manifold);
	}

	bool PhysicsEngine::FindTerrainContactPoints(Entity& entity, TerrainContactManifold& manifold)
	{
		if (entity.HasComponent<SphereColliderComponent>())
			return FindTerrainContactPointsSphere(entity, manifold);
		else if (entity.HasComponent<BoxColliderComponent>())
			return FindTerrainContactPointsBox(entity, manifold);
		 
	}

	bool PhysicsEngine::FindTerrainContactPointsBox(Entity& entity, TerrainContactManifold& manifold)
	{
		Vector3 worldTranslation = mScene->GetMainCamera()->GetWorldTranslation();

		auto& tc = entity.GetComponent<TransformComponent>();
		auto& bcc = entity.GetComponent<BoxColliderComponent>();
		Planet& planet = *mScene->GetPlanet();

		ShapeBox* box = bcc.Collider.get();

		Vector3 planetCenter = Vector3(planet.GetTranslation()) + worldTranslation;

		bool hasContact = false;
		std::vector<TerrainContactPoint> contacts;

		for (const Vector3& cornerLocal : box->mPoints)
		{
			double radialDist;
			Vector3 groundNormal;

			Vector3 cornerWorld = Matrix::TransformPointRowVector(cornerLocal, Matrix(tc.GetTransformWithoutScale())); 
			cornerWorld = cornerWorld + worldTranslation;

			double alt = GetAltitudeAtWorldPos(cornerWorld, radialDist, groundNormal);

			if (alt <= 0.0)
			{
				TerrainContactPoint collisionPoint;
				collisionPoint.Normal = groundNormal;
				collisionPoint.Penetration = -alt; // corner altitude below terrain

				// terrain surface radius at this corner
				double surfaceRadius = radialDist - alt;

				collisionPoint.Position = planetCenter + groundNormal * surfaceRadius;

				contacts.push_back(collisionPoint);
				hasContact = true;
			}
		}

		if (!hasContact)
			return false;

		// For now, keep all corner contacts
		manifold.Points.insert(manifold.Points.end(), contacts.begin(), contacts.end());
		return true;
	}

	bool PhysicsEngine::FindTerrainContactPointsSphere(Entity& entity, TerrainContactManifold& manifold)
	{
		Vector3 worldTranslation = mScene->GetMainCamera()->GetWorldTranslation();

		auto& tc = entity.GetComponent<TransformComponent>();
		auto& scc = entity.GetComponent<SphereColliderComponent>();
		Planet& planet = *mScene->GetPlanet();

		double radius = scc.Collider->mRadius;

		double radialDist;
		Vector3 groundNormal;

		double centerAlt = GetAltitudeAtWorldPos(Vector3(tc.Translation) + worldTranslation, radialDist, groundNormal);

		double bottomAlt = centerAlt - radius;

		//If above terrain, no collision
		if (bottomAlt > 0.0)
			return false;

		TerrainContactPoint collisionPoint;
		collisionPoint.Normal = groundNormal;

		collisionPoint.Penetration = -bottomAlt;

		Vector3 planetCenter = Vector3(planet.GetTranslation()) + worldTranslation;

		double surfaceRadius = radialDist - centerAlt;

		collisionPoint.Position = planetCenter + groundNormal * surfaceRadius;

		manifold.Points.push_back(collisionPoint);
		return true;
	}

	void PhysicsEngine::ResolveTerrainCollision(TerrainContactManifold& manifold, double dt)
	{
		Vector3 worldTranslation = mScene->GetMainCamera()->GetWorldTranslation();

		Entity& entity = manifold.Entity;
		auto& rbc = entity.GetComponent<RigidBodyComponent>();
		auto& tc = entity.GetComponent<TransformComponent>();

		if (rbc.InvMass == 0.0 || manifold.Points.empty())
			return;

		const TerrainContactPoint* deepest = nullptr;
		double maxPen = 0.0;

		Vector3 normal(0.0, 0.0, 0.0);

		for (const auto& cp : manifold.Points)
		{
			// Weighted by penetration so more "important" contacts dominate
			normal += cp.Normal * cp.Penetration;

			if (!deepest || cp.Penetration > maxPen)
			{
				maxPen = cp.Penetration;
				deepest = &cp;
			}
		}

		if (maxPen <= 0.0 || !deepest)
			return;

		normal = Vector3::Normalize(normal);

		const double slop = 0.0001;  // very small tolerance
		const double percent = 0.8;     // solve 80% this frame

		double correctionMag = std::max(maxPen - slop, 0.0) * percent;

		Vector3 pos = Vector3(tc.Translation);
		pos += normal * correctionMag;
		tc.Translation = { (float)pos.x, (float)pos.y, (float)pos.z };

		Vector3 linearVelocity = rbc.LinearVelocity;
		Vector3 angularVelocity = rbc.AngularVelocity;

		Vector3 contactPos = deepest->Position;

		Matrix worldNoScale = tc.GetTransformWithoutScale();
		Vector3 CoMWorld = Matrix::TransformPointRowVector(rbc.CenterOfMass, worldNoScale);
		Vector3 CoMPS = CoMWorld + worldTranslation;

		Vector3 r = contactPos - CoMPS;

		Vector3 vRel = linearVelocity + Vector3::Cross(angularVelocity, r);

		double vRelN = Vector3::Dot(vRel, normal);

		double elasticity = rbc.Elasticity;

		const double bounceThreshold = 0.1; // in your velocity units
		if (std::abs(vRelN) < bounceThreshold)
			elasticity = 0.0;

		double invMass = rbc.InvMass;

		Vector3 rn = Vector3::Cross(r, normal);

		Ref<Shape> collider; 
		if (entity.HasComponent<SphereColliderComponent>())
			collider = entity.GetComponent<SphereColliderComponent>().Collider;
		else if (entity.HasComponent<BoxColliderComponent>())
			collider = entity.GetComponent<BoxColliderComponent>().Collider;

		Matrix rotationMatrix = Matrix(entity.GetComponent<TransformComponent>().GetRotation());
		Matrix invInertiaWorld = rotationMatrix.Transpose() * rbc.InvInertiaTensor * rotationMatrix;

		Vector3 invIrn = Matrix::MulMat3(invInertiaWorld, rn);
		double angularTerm = Vector3::Dot(Vector3::Cross(invIrn, r), normal);

		double denom = invMass + angularTerm;

		if (denom < 1e-8)
			return; // avoid divide by zero / super heavy body

		double j = -(1.0 + elasticity) * vRelN / denom;

		Vector3 impulse = j * normal;

		ApplyLinearImpulse(rbc, impulse);
		 
		Vector3 torqueImpulse = Vector3::Cross(r, impulse);

		ApplyImpulseAngular(rbc, invInertiaWorld, torqueImpulse);

		// Friction, Coulomb

		// Recompute relative velocity AFTER normal impulse (important!)
		Vector3 vRel2 = rbc.LinearVelocity + Vector3::Cross(rbc.AngularVelocity, r);

		// Tangential component (remove normal component)
		double vRelN2 = Vector3::Dot(vRel2, normal);
		Vector3 vT = vRel2 - normal * vRelN2;

		double vTlen = vT.Length();
		if (vTlen > 1e-6)
		{
			Vector3 t = vT / vTlen; // tangent direction opposing slip will be handled by sign in jt

			Vector3 rt = Vector3::Cross(r, t);
			Vector3 invI_rt = Matrix::MulMat3(invInertiaWorld, rt);
			double angularTermT = Vector3::Dot(Vector3::Cross(invI_rt, r), t);

			double denomT = rbc.InvMass + angularTermT;
			if (denomT > 1e-8)
			{
				// Desired friction impulse to cancel tangential velocity
				// (negative sign because we want to oppose current tangential motion)
				double jt = -Vector3::Dot(vRel2, t) / denomT;

				// Coulomb limit based on normal impulse magnitude j (from your normal solve)
				double muS = rbc.StaticFriction;
				double muD = rbc.DynamicFriction;

				// If required jt is within static cone => static friction (stick)
				// otherwise dynamic friction (slide)
				double jtMaxStatic = muS * j;

				Vector3 frictionImpulse;
				if (std::abs(jt) <= jtMaxStatic)
				{
					// static: fully cancel tangential motion (within limit)
					frictionImpulse = jt * t;
				}
				else
				{
					// dynamic: clamp to muD * j in opposite direction of slip
					double jtClamped = -muD * j * (Vector3::Dot(vRel2, t) > 0.0 ? 1.0 : -1.0);
					frictionImpulse = jtClamped * t;
				}

				ApplyLinearImpulse(rbc, frictionImpulse);

				Vector3 frictionTorque = Vector3::Cross(r, frictionImpulse);
				ApplyImpulseAngular(rbc, invInertiaWorld, frictionTorque);
			}
		}
	}

	void PhysicsEngine::UpdateMassProperties()
	{
		// Check sphere colliders
		auto sphereView = mScene->mRegistry.view<RigidBodyComponent, SphereColliderComponent>();
		for (auto entity : sphereView)
		{
			auto& scc = sphereView.get<SphereColliderComponent>(entity);
			if (!scc.IsDirty)
				continue;

			scc.Collider->CalculateBounds();

			auto& rbc = sphereView.get<RigidBodyComponent>(entity);
			rbc.InertiaTensor = ComputeSphereInertiaTensor((1.0 / rbc.InvMass), scc.Collider->mRadius);
			rbc.InvInertiaTensor = Matrix::Inverse(rbc.InertiaTensor);
			scc.IsDirty = false;
		}

		// Check box colliders
		auto boxView = mScene->mRegistry.view<RigidBodyComponent, BoxColliderComponent>();
		for (auto entity : boxView)
		{
			auto& bcc = boxView.get<BoxColliderComponent>(entity);
			if (!bcc.IsDirty)
				continue;

			bcc.Collider->CalculateBounds();

			auto& rbc = boxView.get<RigidBodyComponent>(entity);
			rbc.InertiaTensor = ComputeBoxInertiaTensor((1.0 / rbc.InvMass), bcc.Collider->mSize, rbc.CenterOfMass);
			rbc.InvInertiaTensor = Matrix::Inverse(rbc.InertiaTensor);
			bcc.IsDirty = false;
		}
	}

	Matrix PhysicsEngine::ComputeSphereInertiaTensor(double mass, double radius)
	{
		Matrix tensor = Matrix::Zero();

		tensor.m_00 = 0.4 * mass * radius * radius;
		tensor.m_11 = 0.4 * mass * radius * radius;
		tensor.m_22 = 0.4 * mass * radius * radius;
		tensor.m_33 = 1.0;

		return tensor;
	}

	Matrix PhysicsEngine::ComputeBoxInertiaTensor(double mass, const Vector3& boxSize, const Vector3& centerOfMass)
	{
		// Base inertia for a solid box about its own center
		const double w = boxSize.x * 2.0;
		const double h = boxSize.y * 2.0;
		const double d = boxSize.z * 2.0;

		Matrix tensor = Matrix::Zero();
		tensor.m_00 = (h * h + d * d) * mass * (1.0 / 12.0);
		tensor.m_11 = (w * w + d * d) * mass * (1.0 / 12.0);
		tensor.m_22 = (w * w + h * h) * mass * (1.0 / 12.0);
		tensor.m_33 = 1.0;

		// Parallel axis theorem: shift from collider center to body center of mass
		// I = I_cm + m * (|d|^2 * E - d (x) d)
		// Only needed if the collider center is offset from the body's CoM
		const double dx = centerOfMass.x;
		const double dy = centerOfMass.y;
		const double dz = centerOfMass.z;
		const double d2 = dx * dx + dy * dy + dz * dz;

		if (d2 > 0.0)
		{
			// Diagonal: add m * (|d|^2 - d_i^2)  which equals m * (sum of other two d components squared)
			tensor.m_00 += mass * (dy * dy + dz * dz);
			tensor.m_11 += mass * (dx * dx + dz * dz);
			tensor.m_22 += mass * (dx * dx + dy * dy);

			// Off-diagonal: subtract m * d_i * d_j
			tensor.m_01 -= mass * dx * dy;
			tensor.m_02 -= mass * dx * dz;
			tensor.m_10 -= mass * dy * dx;
			tensor.m_11 -= 0.0; // not needed, just for clarity
			tensor.m_12 -= mass * dy * dz;
			tensor.m_20 -= mass * dz * dx;
			tensor.m_21 -= mass * dz * dy;
		}

		return tensor;
	}

}