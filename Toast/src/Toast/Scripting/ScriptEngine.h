#pragma once

#include <string>

#include "Toast/Scene/Scene.h"
#include "Toast/Scene/Entity.h"

#include "Toast/Scripting/ScriptEvent.h"

extern "C" {
	typedef struct _MonoImage MonoImage;
	typedef struct _MonoClass MonoClass;
	typedef struct _MonoMethod MonoMethod;
	typedef struct _MonoObject MonoObject;
	typedef struct _MonoAssembly MonoAssembly;
	typedef struct _MonoClassField MonoClassField;
}

namespace Toast {

	enum class ScriptFieldType
	{
		None = 0,
		Float, Double,
		Byte, Char, Short, Int, Long, Bool,
		UByte, UShort, UInt, ULong,
		Vector2, Vector3, Vector4,
		Entity
	};

	struct ScriptField
	{
		std::string Name;
		ScriptFieldType Type;

		MonoClassField* ClassField;
	};

	// ScriptField + data storage
	struct ScriptFieldInstance
	{
		ScriptField Field;

		ScriptFieldInstance()
		{
			memset(mBuffer, 0, sizeof(mBuffer));
		}

		template<typename T>
		T GetValue()
		{
			static_assert(sizeof(T) <= 16, "Type to large!");
			return *(T*)mBuffer;
		}

		template<typename T>
		void SetValue(T value)
		{
			static_assert(sizeof(T) <= 16, "Type to large!");
			memcpy(mBuffer, &value, sizeof(T));

		}

	private:
		uint8_t mBuffer[16];

		friend class ScriptEngine;
		friend class ScriptInstance;
	};

	using ScriptFieldMap = std::unordered_map<std::string, ScriptFieldInstance>;

	struct ScriptMethod 
	{
		MonoMethod* Method = nullptr;
		ScriptFieldType ParameterType = ScriptFieldType::None;
	};

	struct ScriptArgument
	{
		ScriptFieldType Type = ScriptFieldType::None; // None = no argument

		template<typename T>
		T GetValue() const
		{
			TOAST_STATIC_ASSERT(sizeof(T) <= 16, "Type too large!");
			return *(const T*)mBuffer;
		}

		template<typename T>
		void SetValue(T value)
		{
			TOAST_STATIC_ASSERT(sizeof(T) <= 16, "Type too large!");
			memcpy(mBuffer, &value, sizeof(T));
		}

	private:
		uint8_t mBuffer[16] = {};
	};

	class ScriptClass
	{
	public:
		ScriptClass() = default;
		ScriptClass(const std::string& classNamespace, const std::string& className, bool isCore = false);

		uint32_t Instantiate();
		MonoMethod* GetMethod(const std::string& name, int parameterCount);
		MonoObject* InvokeMethod(uint32_t instance, MonoMethod* method, void** params = nullptr);

		const std::unordered_map<std::string, ScriptField>& GetFields() const { return mFields; }

		const std::map<std::string, ScriptMethod>& GetMethods() const { return mMethods; }
	private:
		std::string mClassNamespace;
		std::string mClassName;

		std::unordered_map<std::string, ScriptField> mFields;

		std::map<std::string, ScriptMethod> mMethods;

		MonoClass* mMonoClass = nullptr;

		friend class ScriptEngine;
	};

	class ScriptInstance
	{
	public:
		ScriptInstance(Ref<ScriptClass> scriptClass, Entity entity);

		void InvokeOnCreate();
		void InvokeOnDestroy();
		void InvokeOnUpdate(float ts);
		bool InvokeOnEvent(const ScriptEvent& scriptEvent);
		void InvokeOnOriginShift(const DirectX::XMFLOAT3& offset);
		bool InvokeMethodByName(const std::string& methodName, ScriptFieldType argumentType = ScriptFieldType::None, void* argument = nullptr);

		Ref<ScriptClass> GetScriptClass() { return mScriptClass; }

		uint32_t GetInstanceHandle() const { return mInstance; }

		template<typename T>
		T GetFieldValue(const std::string& name)
		{
			static_assert(sizeof(T) <= 16, "Type to large!");

			bool success = GetFieldValueInternal(name, sFieldValueBuffer);
			if (!success)
				return T();

			return *(T*)sFieldValueBuffer;
		}

		template<typename T>
		void SetFieldValue(const std::string& name, T value)
		{
			static_assert(sizeof(T) <= 16, "Type to large!");

			SetFieldValueInternal(name, &value);
		}

		MonoObject* GetManagedObject();
	private:
		bool GetFieldValueInternal(const std::string& name, void* buffer);
		bool SetFieldValueInternal(const std::string& name, const void* value);
	private:
		Ref<ScriptClass> mScriptClass;

		uint32_t mInstance = 0;
		MonoMethod* mConstructor = nullptr;
		MonoMethod* mOnCreateMethod = nullptr;
		MonoMethod* mOnDestroyMethod = nullptr;
		MonoMethod* mOnUpdateMethod = nullptr;
		MonoMethod* mOnEventMethod = nullptr;
		MonoMethod* mOnOriginShiftMethod = nullptr;

		inline static char sFieldValueBuffer[16];

		friend class ScriptEngine;
		friend struct ScriptFieldInstance;
	};

	class ScriptEngine
	{
	public:
		static void Init();
		static void Shutdown();

		static bool LoadCoreAssembly(const std::filesystem::path& filepath);
		static bool LoadGameAssembly(const std::filesystem::path& filepath);
		static bool LoadProjectAssemblies(const std::filesystem::path& projectRoot, const std::string& projectName);

		static void ReloadAssembly();

		static void OnRuntimeStart(Scene* scene);
		static void OnRuntimeStop();

		static bool EntityClassExists(const std::string& fullClassName);
		static void OnCreateEntity(Entity entity);
		static void OnCreateEntityWithClass(Entity entity, const std::string& className);
		static void OnUpdateEntity(Entity entity, Timestep ts);
		static void OnOriginShiftEntity(Entity entity, const DirectX::XMFLOAT3& offset);
		static bool OnEventEntity(Entity entity, const ScriptEvent& scriptEvent);
		static bool InvokeEntityMethod(Entity entity, const std::string& methodName, const ScriptArgument& argument = {});

		static std::filesystem::path GetGameAssemblyPath(const std::filesystem::path& projectRoot, const std::string& projectNamespace);

		static Scene* GetSceneContext();
		static Ref<ScriptInstance> GetEntityScriptInstance(UUID entityID);

		static Ref<ScriptClass> GetEntityClass(const std::string& name);
		static Ref<ScriptClass> GetEntityScriptClass(Entity entity);
		// Returns all entity classes found in the loaded app assembly.
		static const std::unordered_map<std::string, Ref<ScriptClass>>& GetEntityClasses();
		static ScriptFieldMap& GetScriptFieldMap(Entity entity);

		static MonoImage* GetCoreAssemblyImage();

		static MonoObject* GetManagedInstance(UUID uuid);

		static std::filesystem::path GetEntityClassSourcePath(const std::string& fullClassName);

		static bool IsValidIdentifier(const std::string& name);
		static std::string SanitizeNamespace(const std::string& name);
		static bool WriteScriptTemplate(const std::filesystem::path& target, const std::string& nameSpace, const std::string& className);

		static void SetOnAssemblyReloadCallback(const std::function<void()>& cb);
		static AssetHandle ResolveScriptHandleFromClass(const std::string& fullClassName);
		static bool CompileScripts(const std::filesystem::path& assetDir, const std::filesystem::path& outputDll);

		static bool IsGameDLLLoaded();
		static const std::string& GetProjectNamespace();

		static bool AreScriptsStale();
	private:
		static void InitMono();
		static void ShutdownMono();

		static uint32_t InstantiateClass(MonoClass* monoClass);
		static void LoadAssemblyClasses();

		friend class ScriptClass;
		friend class ScriptGlue;
	};

	namespace Utils {

		inline const char* ScriptFieldTypeToString(ScriptFieldType fieldType)
		{
			switch (fieldType)
			{
			case ScriptFieldType::None:	return "None";
			case ScriptFieldType::Float:	return "Float";
			case ScriptFieldType::Double:	return "Double";
			case ScriptFieldType::Bool:		return "Bool";
			case ScriptFieldType::Char:		return "Char";
			case ScriptFieldType::Byte:		return "Byte";
			case ScriptFieldType::Short:	return "Short";
			case ScriptFieldType::Int:		return "Int";
			case ScriptFieldType::Long:		return "Long";
			case ScriptFieldType::UByte:	return "UByte";
			case ScriptFieldType::UShort:	return "UShort";
			case ScriptFieldType::UInt:		return "UInt";
			case ScriptFieldType::ULong:	return "ULong";
			case ScriptFieldType::Vector2:	return "Vector2";
			case ScriptFieldType::Vector3:	return "Vector3";
			case ScriptFieldType::Vector4:	return "Vector4";
			case ScriptFieldType::Entity:	return "Entity";
			}

			TOAST_CORE_ASSERT(false, "Unknown ScriptFieldType");
			return "None";
		}

		inline ScriptFieldType ScriptFieldTypeFromString(std::string_view fieldType)
		{
			if (fieldType == "None")	return ScriptFieldType::None;
			if (fieldType == "Float")	return ScriptFieldType::Float;
			if (fieldType == "Double")	return ScriptFieldType::Double;
			if (fieldType == "Bool")	return ScriptFieldType::Bool;
			if (fieldType == "Char")	return ScriptFieldType::Char;
			if (fieldType == "Byte")	return ScriptFieldType::Byte;
			if (fieldType == "Short")	return ScriptFieldType::Short;
			if (fieldType == "Int")		return ScriptFieldType::Int;
			if (fieldType == "Long")	return ScriptFieldType::Long;
			if (fieldType == "UByte")	return ScriptFieldType::UByte;
			if (fieldType == "UShort")	return ScriptFieldType::UShort;
			if (fieldType == "UInt")	return ScriptFieldType::UInt;
			if (fieldType == "ULong")	return ScriptFieldType::ULong;
			if (fieldType == "Vector2") return ScriptFieldType::Vector2;
			if (fieldType == "Vector3") return ScriptFieldType::Vector3;
			if (fieldType == "Vector4") return ScriptFieldType::Vector4;
			if (fieldType == "Entity")	return ScriptFieldType::Entity;

			TOAST_CORE_ASSERT(false, "Unknown ScriptFieldType");
			return ScriptFieldType::None;
		}
	}
}