#include "tpch.h"
#include "ScriptEngine.h"

#include "Toast/Scripting/ScriptGlue.h"

#include <mono/jit/jit.h>
#include <mono/metadata/assembly.h>
#include <mono/metadata/tabledefs.h>
#include <mono/metadata/loader.h>

#include "FileWatch.h"

#include "Toast/Core/Application.h"
#include "Toast/Core/Buffer.h"
#include "Toast/Core/FileSystem.h"

namespace Toast {

	static std::unordered_map<std::string, ScriptFieldType> sScriptFieldTypeMap =
	{
		{ "System.Single", ScriptFieldType::Float },
		{ "System.Double", ScriptFieldType::Double },
		{ "System.Boolean", ScriptFieldType::Bool },
		{ "System.Char", ScriptFieldType::Char },
		{ "System.Int16", ScriptFieldType::Short },
		{ "System.Int32", ScriptFieldType::Int },
		{ "System.Int64", ScriptFieldType::Long },
		{ "System.Byte", ScriptFieldType::Byte },
		{ "System.UInt16", ScriptFieldType::UShort },
		{ "System.UInt32", ScriptFieldType::UInt },
		{ "System.UInt64", ScriptFieldType::ULong },

		{ "Toast.Vector2", ScriptFieldType::Vector2 },
		{ "Toast.Vector3", ScriptFieldType::Vector3 },
		{ "Toast.Vector4", ScriptFieldType::Vector4 },

		{ "Toast.Entity", ScriptFieldType::Entity },
	};

	namespace Utils 
	{

		static void LogManagedException(MonoObject* exception, const std::string& className, MonoMethod* method)
		{
			MonoString* description = mono_object_to_string(exception, nullptr);
			if (!description)
			{
				TOAST_CORE_ERROR("[Script]: %s.%s threw (description unavailable)", className.c_str(), mono_method_get_name(method));
				return;
			}

			char* utf8 = mono_string_to_utf8(description);
			TOAST_CORE_ERROR("[Script] %s.%s threw: %s", className.c_str(), mono_method_get_name(method), utf8);
			mono_free(utf8);

			return;
		}

		static MonoAssembly* LoadMonoAssembly(const std::filesystem::path& assemblyPath)
		{
			Buffer fileData = FileSystem::ReadFileBinary(assemblyPath);

			// NOTE: We can't use this image for anything other than loading the assembly because this image doesn't have a reference to the assembly
			MonoImageOpenStatus status;
			MonoImage* image = mono_image_open_from_data_full(&fileData.Read<char>(), fileData.Size, 1, &status, 0);

			if (status != MONO_IMAGE_OK)
			{
				const char* errorMessage = mono_image_strerror(status);
				return nullptr;
			}

			std::string pathString = assemblyPath.string();
			MonoAssembly* assembly = mono_assembly_load_from_full(image, pathString.c_str(), &status, 0);
			mono_image_close(image);

			fileData.Release();

			return assembly;
		}

		void PrintAssemblyTypes(MonoAssembly* assembly)
		{
			MonoImage* image = mono_assembly_get_image(assembly);
			const MonoTableInfo* typeDefinitionsTable = mono_image_get_table_info(image, MONO_TABLE_TYPEDEF);
			int32_t numTypes = mono_table_info_get_rows(typeDefinitionsTable);

			for (int32_t i = 0; i < numTypes; i++)
			{
				uint32_t cols[MONO_TYPEDEF_SIZE];
				mono_metadata_decode_row(typeDefinitionsTable, i, cols, MONO_TYPEDEF_SIZE);

				const char* nameSpace = mono_metadata_string_heap(image, cols[MONO_TYPEDEF_NAMESPACE]);
				const char* name = mono_metadata_string_heap(image, cols[MONO_TYPEDEF_NAME]);

				TOAST_CORE_INFO("%s.%s", nameSpace, name);
			}
		}

		ScriptFieldType MonoTypeToScriptFieldType(MonoType* monoType)
		{
			std::string typeName = mono_type_get_name(monoType);

			auto it = sScriptFieldTypeMap.find(typeName);
			if (it == sScriptFieldTypeMap.end())
				return ScriptFieldType::None;

			return it->second;
		}

		static ScriptFieldType GetMethodParameterType(MonoMethod* method)
		{
			MonoMethodSignature* signature = mono_method_signature(method);
			if (mono_signature_get_param_count(signature) != 1)
				return ScriptFieldType::None;

			void* paramIterator = nullptr;
			MonoType* paramType = mono_signature_get_params(signature, &paramIterator);
			if (!paramType || mono_type_is_byref(paramType))
				return ScriptFieldType::None;

			return MonoTypeToScriptFieldType(paramType);
		}

		static bool IsSupportedParameterType(ScriptFieldType type)
		{
			return type == ScriptFieldType::Entity;
		}

		static bool IsInvokableMethod(MonoMethod* method)
		{
			uint32_t flags = mono_method_get_flags(method, nullptr);

			if ((flags & METHOD_ATTRIBUTE_MEMBER_ACCESS_MASK) != METHOD_ATTRIBUTE_PUBLIC)
				return false;

			if (flags & (METHOD_ATTRIBUTE_STATIC | METHOD_ATTRIBUTE_SPECIAL_NAME))
				return false;

			const uint32_t paramCount = mono_signature_get_param_count(mono_method_signature(method));
			if (paramCount > 1)
				return false;

			if (paramCount == 1 && !IsSupportedParameterType(GetMethodParameterType(method)))
				return false;

			// OnUpdate(float) and OnEvent(Event) are excluded by their parameter type, this checks OnCreate
			return strcmp(mono_method_get_name(method), "OnCreate") != 0;
		}

	}

	struct ScriptEngineData
	{
		MonoDomain* RootDomain = nullptr;
		MonoDomain* AppDomain = nullptr;

		MonoAssembly* CoreAssembly = nullptr;
		MonoImage* CoreAssemblyImage = nullptr;

		MonoAssembly* GameAssembly = nullptr;
		MonoImage* GameAssemblyImage = nullptr;

		std::filesystem::path CoreAssemblyFilepath;
		std::filesystem::path GameAssemblyFilepath;

		ScriptClass EntityClass;

		std::unordered_map<std::string, Ref<ScriptClass>> EntityClasses;
		std::unordered_map<UUID, Ref<ScriptInstance>> EntityInstances;
		std::unordered_map<UUID, ScriptFieldMap> EntityScriptFields;

		Scope<filewatch::FileWatch<std::string>> GameAssemblyFileWatcher;
		bool AssemblyReloadPending = false;

		std::unordered_map<std::string, std::filesystem::path> ClassSourcePaths;
		std::unordered_map<std::string, AssetHandle> ClassSourceHandles;

		std::filesystem::path ProjectRoot;
		std::string ProjectNamespace;
		bool GameDLLLoaded = false;
		std::function<void()> OnAssemblyReload;

		// Runtime
		Scene* SceneContext = nullptr;
	};

	static ScriptEngineData* sData = nullptr;

	static void OnAppAssemblyFileSystemEvent(const std::string& path, const filewatch::Event change_type)
	{
		if (!sData->AssemblyReloadPending && change_type == filewatch::Event::modified)
		{
			sData->AssemblyReloadPending = true;

			Application::Get().SubmitToMainThread([]()
				{
					sData->GameAssemblyFileWatcher.reset();
					ScriptEngine::ReloadAssembly();
				});
		}
	}

	void ScriptEngine::Init()
	{
		sData = new ScriptEngineData();

		InitMono();
		ScriptGlue::RegisterFunctions();

		bool status = LoadCoreAssembly("assets/scripts/Toast-ScriptCore.dll");
		if(!status)
		{
			TOAST_CORE_ERROR("[ScriptEngine] Could not load Toast-ScriptCore aseembly.");
			return;
		}

		ScriptGlue::RegisterComponents();

		// Retrieve and instantiate entity class (with constructor)
		sData->EntityClass = ScriptClass("Toast", "Entity", true);
	}

	void ScriptEngine::Shutdown()
	{
		ShutdownMono();

		delete sData;
	}

	void ScriptEngine::InitMono()
	{
		mono_set_assemblies_path("mono/lib");

		// Create the root domain
		MonoDomain* rootDomain = mono_jit_init("ToastJITRuntime");
		TOAST_CORE_ASSERT(rootDomain, "Root domain is a nullptr");

		// Store the root domain pointer
		sData->RootDomain = rootDomain;
	}

	void ScriptEngine::ShutdownMono()
	{
		mono_domain_set(mono_get_root_domain(), false);

		mono_domain_unload(sData->AppDomain);
		sData->AppDomain = nullptr;

		mono_jit_cleanup(sData->RootDomain);
		sData->RootDomain = nullptr;
	}

	bool ScriptEngine::LoadCoreAssembly(const std::filesystem::path& filepath)
	{
		sData->AppDomain = mono_domain_create_appdomain("ToastScriptRuntime", nullptr);
		mono_domain_set(sData->AppDomain, true);

		sData->CoreAssemblyFilepath = filepath;
		sData->CoreAssembly = Utils::LoadMonoAssembly(filepath);

		if (sData->CoreAssembly == nullptr)
			return false;

		sData->CoreAssemblyImage = mono_assembly_get_image(sData->CoreAssembly);

		return true;
	}

	bool ScriptEngine::LoadGameAssembly(const std::filesystem::path& filepath)
	{
		sData->GameAssemblyFilepath = filepath;
		sData->GameAssembly = Utils::LoadMonoAssembly(filepath);

		if (sData->GameAssembly == nullptr)
			return false;

		sData->GameAssemblyImage = mono_assembly_get_image(sData->GameAssembly);

		sData->GameAssemblyFileWatcher = CreateScope<filewatch::FileWatch<std::string>>(filepath.string(), OnAppAssemblyFileSystemEvent);
		sData->AssemblyReloadPending = false;

		return true;
	}

	bool ScriptEngine::LoadProjectAssemblies(const std::filesystem::path& projectRoot, const std::string& projectName)
	{
		TOAST_CORE_INFO("[ScriptEngine] LoadProjectAssemblies");

		if (sData->AppDomain)
		{
			mono_domain_set(mono_get_root_domain(), false);
			mono_domain_unload(sData->AppDomain);
			sData->AppDomain = nullptr;
		}

		sData->GameAssembly = nullptr;
		 
		sData->GameAssemblyImage = nullptr;
		sData->GameAssemblyFileWatcher = nullptr;

		sData->EntityClasses.clear();
		sData->EntityInstances.clear();
		sData->ClassSourcePaths.clear();
		sData->ClassSourceHandles.clear();

		sData->ProjectRoot = projectRoot;
		sData->ProjectNamespace = SanitizeNamespace(projectName);
		
		if (!LoadCoreAssembly(sData->CoreAssemblyFilepath))
		{
			TOAST_CORE_ERROR("[ScriptEngine] Failed to reload core assembly.");
			return false;
		}

		ScriptGlue::RegisterComponents();
		sData->EntityClass = ScriptClass("Toast", "Entity", true);

		std::filesystem::path dllPath = GetGameAssemblyPath(sData->ProjectRoot, sData->ProjectNamespace);

		if (!std::filesystem::exists(dllPath))
		{
			TOAST_CORE_WARN("[ScriptEngine] No game assembly at '%s' - scripts disabled until compiled.", dllPath.string().c_str());
			return false;
		}

		if (!LoadGameAssembly(dllPath))
		{
			TOAST_CORE_ERROR("[ScriptEngine] Failed to load game assembly '%s'", dllPath.string().c_str());
			return false;
		}

		LoadAssemblyClasses();
		sData->GameDLLLoaded = true;

		TOAST_CORE_INFO("[ScriptEngine] Game assembly loaded: '%s' (%d entity classes)", dllPath.string().c_str(), (int)sData->EntityClasses.size());
		return true;
	}

	void ScriptEngine::ReloadAssembly()
	{
		TOAST_CORE_INFO("[ScriptEngine] ReloadAssembly from '%s'", sData->GameAssemblyFilepath.string().c_str());

		mono_domain_set(mono_get_root_domain(), false);

		mono_domain_unload(sData->AppDomain);

		LoadCoreAssembly(sData->CoreAssemblyFilepath);
		LoadGameAssembly(sData->GameAssemblyFilepath);

		LoadAssemblyClasses();

		ScriptGlue::RegisterComponents();

		sData->EntityClass = ScriptClass("Toast", "Entity", true);

		if (sData->OnAssemblyReload)
			sData->OnAssemblyReload();
	}

	void ScriptEngine::OnRuntimeStart(Scene* scene)
	{
		sData->SceneContext = scene;
	}

	void ScriptEngine::OnRuntimeStop()
	{
		for (auto& [entityID, instance] : sData->EntityInstances)
			instance->InvokeOnDestroy();

		sData->SceneContext = nullptr;

		sData->EntityInstances.clear();
	}

	bool ScriptEngine::EntityClassExists(const std::string& fullClassName)
	{
		return sData->EntityClasses.find(fullClassName) != sData->EntityClasses.end();
	}

	void ScriptEngine::OnCreateEntityWithClass(Entity entity, const std::string& className)
	{
		if (ScriptEngine::EntityClassExists(className))
		{
			UUID entityID = entity.GetUUID();
			Ref<ScriptInstance> instance = CreateRef<ScriptInstance>(sData->EntityClasses[className], entity);
			sData->EntityInstances[entityID] = instance;

			// Copy field values
			if (sData->EntityScriptFields.find(entityID) != sData->EntityScriptFields.end())
			{
				const ScriptFieldMap& fieldMap = sData->EntityScriptFields.at(entityID);
				for (const auto& [name, fieldInstance] : fieldMap)
					instance->SetFieldValueInternal(name, fieldInstance.mBuffer);
			}
			instance->InvokeOnCreate();
		}
	}

	void ScriptEngine::OnCreateEntity(Entity entity)
	{
		if (!sData->GameDLLLoaded) 
			return;

		const auto& sc = entity.GetComponent<ScriptComponent>();
		OnCreateEntityWithClass(entity, sc.ClassName);
	}

	void ScriptEngine::OnUpdateEntity(Entity entity, Timestep ts)
	{
		if (!sData->GameDLLLoaded) 
			return;

		UUID entityUUID = entity.GetUUID();
		if (sData->EntityInstances.find(entity.GetUUID()) != sData->EntityInstances.end())
		{
			Ref<ScriptInstance> instance = sData->EntityInstances[entityUUID];
			instance->InvokeOnUpdate((float)ts);
		}
		else
			TOAST_CORE_ERROR("Could not find ScriptInstance for entity instance %d", entityUUID);
	}

	void ScriptEngine::OnOriginShiftEntity(Entity entity, const DirectX::XMFLOAT3& offset)
	{
		if (!sData->GameDLLLoaded)
			return;

		auto it = sData->EntityInstances.find(entity.GetUUID());
		if (it != sData->EntityInstances.end())
			it->second->InvokeOnOriginShift(offset);
	}

	bool ScriptEngine::OnEventEntity(Entity entity, const ScriptEvent& scriptEvent)
	{
		if (!sData->GameDLLLoaded) 
			return false;

		UUID entityUUID = entity.GetUUID();
		TOAST_CORE_ASSERT(sData->EntityInstances.find(entity.GetUUID()) != sData->EntityInstances.end(), "Entity Instance does not exist!");

		Ref<ScriptInstance> instance = sData->EntityInstances[entityUUID];
		instance->InvokeOnEvent(scriptEvent);
	}

	static uint32_t CreateManagedEntity(UUID entityID)
	{
		uint32_t handle = sData->EntityClass.Instantiate();

		void* param = &entityID;
		sData->EntityClass.InvokeMethod(handle, sData->EntityClass.GetMethod(".ctor", 1), &param);

		return handle;
	}

	bool ScriptEngine::InvokeEntityMethod(Entity entity, const std::string& methodName, const ScriptArgument& argument)
	{
		if (!sData->GameDLLLoaded)
			return false;

		Ref<ScriptInstance> instance = GetEntityScriptInstance(entity.GetUUID());
		if (!instance)
		{
			TOAST_CORE_WARN("[ScriptEngine] Entity '%llu' has no script instance - cannot call '%s'", (uint64_t)entity.GetUUID(), methodName.c_str());
			return false;
		}

		uint32_t argumentHandle = 0;
		void* argumentValue = nullptr;

		switch (argument.Type)
		{
		case ScriptFieldType::None:
			break;
		case ScriptFieldType::Entity:
		{
			UUID argumentID = argument.GetValue<uint64_t>();
			if (!sData->SceneContext || !sData->SceneContext->FindEntityByUUID(argumentID))
			{
				TOAST_CORE_WARN("[ScriptEngine] Argument entity '%llu' for '%s' not found", (uint64_t)argumentID, methodName.c_str());
				return false;
			}

			argumentHandle = CreateManagedEntity(argumentID);
			argumentValue = mono_gchandle_get_target(argumentHandle);
			break;
		}
		default:
		{
			TOAST_CORE_WARN("[ScriptEngine] Argument type '%s' for '%s' is not supported", Utils::ScriptFieldTypeToString(argument.Type), methodName.c_str());
			return false;
		}
		}

		const bool invoked = instance->InvokeMethodByName(methodName, argument.Type, argumentValue);

		if (argumentHandle)
			mono_gchandle_free(argumentHandle);

		if (!invoked)
		{
			const char* typeName = argument.Type == ScriptFieldType::None ? "" : Utils::ScriptFieldTypeToString(argument.Type);
			TOAST_CORE_WARN("[ScriptEngine] No public method '%s(%s)' on entity '%llu'", methodName.c_str(), typeName, (uint64_t)entity.GetUUID());
			return false;
		}

		return true;
	}

	std::filesystem::path ScriptEngine::GetGameAssemblyPath(const std::filesystem::path& projectRoot, const std::string& projectNamespace)
	{
		return projectRoot / "Binaries" / (projectNamespace + ".dll");
	}

	Scene* ScriptEngine::GetSceneContext()
	{
		return sData->SceneContext;
	}

	Ref<ScriptInstance> ScriptEngine::GetEntityScriptInstance(UUID entityID)
	{
		auto it = sData->EntityInstances.find(entityID);
		if (it == sData->EntityInstances.end())
			return nullptr;

		return it->second;
	}

	Ref<ScriptClass> ScriptEngine::GetEntityClass(const std::string& name)
	{
		if (sData->EntityClasses.find(name) == sData->EntityClasses.end())
			return nullptr;

		return sData->EntityClasses.at(name);
	}

	Ref<ScriptClass> ScriptEngine::GetEntityScriptClass(Entity entity)
	{
		if (!entity.HasComponent<ScriptComponent>())
			return nullptr;

		return GetEntityClass(entity.GetComponent<ScriptComponent>().ClassName);
	}

	const std::unordered_map<std::string, Ref<ScriptClass>>& ScriptEngine::GetEntityClasses()
	{
		return sData->EntityClasses;
	}

	ScriptFieldMap& ScriptEngine::GetScriptFieldMap(Entity entity)
	{
		TOAST_CORE_ASSERT(entity, "");

		UUID entityID = entity.GetUUID();

		return sData->EntityScriptFields[entityID];
	}

	void ScriptEngine::LoadAssemblyClasses()
	{
		sData->EntityClasses.clear();
		sData->ClassSourcePaths.clear();
		sData->ClassSourceHandles.clear();

		AssetManager::Each(AssetType::Script, [&](AssetHandle handle, const AssetMetadata& metadata)
			{
				std::string stem = metadata.FilePath.stem().string();
				sData->ClassSourcePaths[stem] = metadata.FilePath;   // relative
				sData->ClassSourceHandles[stem] = handle;
			});

		const MonoTableInfo* typeDefinitionsTable = mono_image_get_table_info(sData->GameAssemblyImage, MONO_TABLE_TYPEDEF);
		int32_t numTypes = mono_table_info_get_rows(typeDefinitionsTable);
		MonoClass* entityClass = mono_class_from_name(sData->CoreAssemblyImage, "Toast", "Entity");

		for (int32_t i = 0; i < numTypes; i++)
		{
			uint32_t cols[MONO_TYPEDEF_SIZE];
			mono_metadata_decode_row(typeDefinitionsTable, i, cols, MONO_TYPEDEF_SIZE);

			const char* nameSpace = mono_metadata_string_heap(sData->GameAssemblyImage, cols[MONO_TYPEDEF_NAMESPACE]);
			const char* className = mono_metadata_string_heap(sData->GameAssemblyImage, cols[MONO_TYPEDEF_NAME]);
			std::string fullName;
			if (strlen(nameSpace) != 0)
			{
				fullName.append(nameSpace);
				fullName.append(".");
				fullName.append(className);
			}
			else
				fullName = className;

			MonoClass* monoClass = mono_class_from_name(sData->GameAssemblyImage, nameSpace, className);
			if (!monoClass)
			{
				TOAST_CORE_CRITICAL("Failed to resolve type: %s.%s", nameSpace, className);
				continue;
			}

			if (monoClass == entityClass)
				continue;

			bool isEntity = mono_class_is_subclass_of(monoClass, entityClass, false);
			if (!isEntity)
				continue;

			Ref<ScriptClass> scriptClass = CreateRef<ScriptClass>(nameSpace, className);
			sData->EntityClasses[fullName] = scriptClass;

			int fieldCount = mono_class_num_fields(monoClass);

			TOAST_CORE_WARN("%s has %d fields: ", className, fieldCount);
			void* iterator = nullptr;
			while (MonoClassField* field = mono_class_get_fields(monoClass, &iterator))
			{
				const char* fieldName = mono_field_get_name(field);
				uint32_t flags = mono_field_get_flags(field);
				if (flags & FIELD_ATTRIBUTE_PUBLIC)
				{
					MonoType* type = mono_field_get_type(field);
					ScriptFieldType fieldType = Utils::MonoTypeToScriptFieldType(type);
					TOAST_CORE_WARN("   %s (%s)", fieldName, Utils::ScriptFieldTypeToString(fieldType));

					scriptClass->mFields[fieldName] = { fieldName, fieldType, field };
				}
			}

			void* methodIterator = nullptr;
			while (MonoMethod* method = mono_class_get_methods(monoClass, &methodIterator))
			{
				if (!Utils::IsInvokableMethod(method))
					continue;

				const char* methodName = mono_method_get_name(method);
				const ScriptFieldType parameterType = Utils::GetMethodParameterType(method);
				scriptClass->mMethods[methodName] = { method, parameterType };

				TOAST_CORE_WARN("	%s()", methodName);
			}

			//mono_field_get_value()
		}
	}

	MonoImage* ScriptEngine::GetCoreAssemblyImage()
	{
		return sData->CoreAssemblyImage;
	}

	MonoObject* ScriptEngine::GetManagedInstance(UUID uuid)
	{
		TOAST_CORE_ASSERT(sData->EntityInstances.find(uuid) != sData->EntityInstances.end(uuid), "");
		return sData->EntityInstances.at(uuid)->GetManagedObject();
	}

	std::filesystem::path ScriptEngine::GetEntityClassSourcePath(const std::string& fullClassName)
	{
		if (auto it = sData->ClassSourcePaths.find(fullClassName); it != sData->ClassSourcePaths.end())
			return it->second;

		size_t dot = fullClassName.find_last_of('.');
		std::string shortName = (dot == std::string::npos) ? fullClassName : fullClassName.substr(dot + 1);

		if (auto it = sData->ClassSourcePaths.find(shortName); it != sData->ClassSourcePaths.end())
			return it->second;

		return {};
	}

	uint32_t ScriptEngine::InstantiateClass(MonoClass* monoClass)
	{
		MonoObject* instance = mono_object_new(sData->AppDomain, monoClass);
		int32_t instanceHandle = mono_gchandle_new(instance, false);
		mono_runtime_object_init(instance);
		return instanceHandle;
	}

	bool ScriptEngine::IsValidIdentifier(const std::string& name)
	{
		if (name.empty())
			return false;

		// C# identifiers must start with a letter or underscore...
		if (!std::isalpha((unsigned char)name[0]) && name[0] != '_')
			return false;

		// ...and contain only letters, digits, or underscores.
		for (char c : name)
			if (!std::isalnum((unsigned char)c) && c != '_')
				return false;

		return true;
	}


	std::string ScriptEngine::SanitizeNamespace(const std::string& name)
	{
		std::string result;
		result.reserve(name.size());

		for (char c : name)
			if (std::isalnum((unsigned char)c) || c == '_')
				result += c;

		if (result.empty())
			return "Project";                       // fallback for a name with nothing usable

		if (std::isdigit((unsigned char)result[0]))
			result.insert(result.begin(), '_');     // identifiers can't start with a digit

		return result;
	}

	static const char* sEntityScriptTemplate = R"(using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

using Toast;

namespace {NAMESPACE}
{
    public class {CLASSNAME} : Entity
    {
        void OnCreate()
        {
        }

        bool OnEvent(Event e)
        {
			return false;
        }

        void OnUpdate(float ts)
        {
        }
    }
}
)";

	bool ScriptEngine::WriteScriptTemplate(const std::filesystem::path& target, const std::string& nameSpace, const std::string& className)
	{
		std::string contents = sEntityScriptTemplate;

		auto replaceAll = [](std::string& str, const std::string& from, const std::string& to)
			{
				size_t pos = 0;
				while ((pos = str.find(from, pos)) != std::string::npos)
				{
					str.replace(pos, from.length(), to);
					pos += to.length();   // skip past the inserted text
				}
			};

		replaceAll(contents, "{NAMESPACE}", nameSpace);
		replaceAll(contents, "{CLASSNAME}", className);

		// Target may sit in a sub folder that does not exist yet.
		std::filesystem::create_directories(target.parent_path());

		std::ofstream out(target, std::ios::out | std::ios::binary);
		if (!out)
		{
			TOAST_CORE_ERROR("Failed to create script: %s", target.string().c_str());
			return false;
		}

		out << contents;
		return true;
	}

	void ScriptEngine::SetOnAssemblyReloadCallback(const std::function<void()>& cb)
	{
		sData->OnAssemblyReload = cb;
	}

	AssetHandle ScriptEngine::ResolveScriptHandleFromClass(const std::string& fullClassName)
	{
		// ClassSourceHandles is keyed by short name; ClassName is fully qualified.
		size_t dot = fullClassName.find_last_of('.');
		std::string shortName = (dot == std::string::npos) ? fullClassName : fullClassName.substr(dot + 1);

		auto it = sData->ClassSourceHandles.find(shortName);
		if (it == sData->ClassSourceHandles.end())
		{
			TOAST_CORE_WARN("[ScriptAsset] No registered .cs for class '%s'", fullClassName.c_str());
			return AssetHandle(0);
		}

		return it->second;
	}

	bool ScriptEngine::CompileScripts(const std::filesystem::path& assetDir, const std::filesystem::path& outputDll)
	{
		// Gather all the source files
		std::vector<std::filesystem::path> sources;

		AssetManager::Each(AssetType::Script, [&](AssetHandle handle, const AssetMetadata& metadata)
			{
				sources.push_back(assetDir / metadata.FilePath);   // relative -> absolute
			});

		if (sources.empty())
		{
			TOAST_CORE_WARN("[Compile] No registered scripts to compile");
			return false;
		}

		// Build the compile command
		std::filesystem::create_directories(outputDll.parent_path());

		std::string cmd;
		cmd += "\"\"mono\\bin\\mono.exe\"";                        // launcher
		cmd += " \"mono\\lib\\mono\\4.5\\mcs.exe\"";               // compiler (managed)
		cmd += " -target:library";
		cmd += " -out:\"" + outputDll.string() + "\"";
		cmd += " -r:\"assets\\scripts\\Toast-ScriptCore.dll\"";    // the 'using Toast;' reference

		for (const auto& src : sources)
			cmd += " \"" + src.string() + "\"";

		cmd += " 2>&1\"";   // fold stderr into stdout — mcs writes diagnostics to stderr

		// Run command and capture the output
		TOAST_CORE_INFO("[Compile] Compiling %d script(s) -> %s", (int)sources.size(), outputDll.string().c_str());

		FILE* pipe = _popen(cmd.c_str(), "r");
		if (!pipe) 
		{
			TOAST_CORE_ERROR("[Compile] Failed to launch compiler process");
			return false;
		}

		char buffer[512];
		std::string output;
		while (fgets(buffer, sizeof(buffer), pipe))
			output += buffer;

		int exitCode = _pclose(pipe);

		// Report
		if (!output.empty())
		{
			std::istringstream stream(output);
			std::string line;
			while (std::getline(stream, line))
			{
				if (line.empty())
					continue;

				if (line.find(": error") != std::string::npos)
					TOAST_CORE_ERROR("[Compile] %s", line.c_str());
				else if (line.find(": warning") != std::string::npos)
					TOAST_CORE_WARN("[Compile] %s", line.c_str());
				else
					TOAST_CORE_INFO("[Compile] %s", line.c_str());
			}
		}

		if (exitCode != 0)
		{
			TOAST_CORE_ERROR("[Compile] Failed (exit code %d)", exitCode);
			return false;
		}

		TOAST_CORE_INFO("[Compile] Succeeded: %s", outputDll.string().c_str());
		return true;
	}

	bool ScriptEngine::IsGameDLLLoaded()
	{
		return sData->GameDLLLoaded;
	}

	const std::string& ScriptEngine::GetProjectNamespace()
	{
		return sData->ProjectNamespace;
	}

	bool ScriptEngine::AreScriptsStale()
	{
		std::filesystem::path dll = GetGameAssemblyPath(sData->ProjectRoot, sData->ProjectNamespace);
		if (!std::filesystem::exists(dll))
			return false;

		auto dllTime = std::filesystem::last_write_time(dll);

		std::filesystem::path assetDir = sData->ProjectRoot / "Assets";

		for (const auto& [className, relPath] : sData->ClassSourcePaths)
		{
			std::filesystem::path full = assetDir / relPath;
			/*if (std::filesystem::exists(full) && std::filesystem::last_write_time(full) > dllTime)
				return true;*/
			if (std::filesystem::exists(full) && std::filesystem::last_write_time(full) > dllTime)
			{
				TOAST_CORE_WARN("[ScriptEngine] Stale: '%s' (%lld) newer than DLL (%lld)",
					full.string().c_str(),
					(long long)std::filesystem::last_write_time(full).time_since_epoch().count(),
					(long long)dllTime.time_since_epoch().count());
				return true;
			}
		}

		return false;
	}

	ScriptClass::ScriptClass(const std::string& classNamespace, const std::string& className, bool isCore)
		: mClassNamespace(classNamespace), mClassName(className)
	{
		mMonoClass = mono_class_from_name(isCore ? sData->CoreAssemblyImage : sData->GameAssemblyImage, classNamespace.c_str(), className.c_str());
	}

	uint32_t ScriptClass::Instantiate()
	{
		return ScriptEngine::InstantiateClass(mMonoClass);
	}

	MonoMethod* ScriptClass::GetMethod(const std::string& name, int parameterCount)
	{
		return mono_class_get_method_from_name(mMonoClass, name.c_str(), parameterCount);
	}

	MonoObject* ScriptClass::InvokeMethod(uint32_t instance, MonoMethod* method, void** params)
	{
		MonoObject* monoObject = mono_gchandle_get_target(instance);
		MonoObject* exception = nullptr;
		MonoObject* result = mono_runtime_invoke(method, monoObject, params, &exception);

		if (exception)
		{
			Utils::LogManagedException(exception, mClassName, method);
			return nullptr;
		}

		return result;
	}

	ScriptInstance::ScriptInstance(Ref<ScriptClass> scriptClass, Entity entity)
		: mScriptClass(scriptClass)
	{
		mInstance = scriptClass->Instantiate();
		mConstructor = sData->EntityClass.GetMethod(".ctor", 1);
		mOnCreateMethod = scriptClass->GetMethod("OnCreate", 0);
		mOnDestroyMethod = scriptClass->GetMethod("OnDestroy", 0);
		mOnUpdateMethod = scriptClass->GetMethod("OnUpdate", 1);
		mOnEventMethod = scriptClass->GetMethod("OnEvent", 1);
		mOnOriginShiftMethod = scriptClass->GetMethod("OnOriginShift", 1);

		// Call Entity Constructor
		{
			UUID entityID = entity.GetUUID();
			void* param = &entityID;
			mScriptClass->InvokeMethod(mInstance, mConstructor, &param);
		}
	}

	void ScriptInstance::InvokeOnCreate()
	{
		if (mOnCreateMethod)
			mScriptClass->InvokeMethod(mInstance, mOnCreateMethod);
	}  

	void ScriptInstance::InvokeOnDestroy()
	{
		if (mOnDestroyMethod)
			mScriptClass->InvokeMethod(mInstance, mOnDestroyMethod);
	}

	void ScriptInstance::InvokeOnUpdate(float ts)
	{
		if (mOnUpdateMethod)
		{
			void* param = &ts;
			mScriptClass->InvokeMethod(mInstance, mOnUpdateMethod, &param);
		}
	}

	void ScriptInstance::InvokeOnOriginShift(const DirectX::XMFLOAT3& offset)
	{
		if (mOnOriginShiftMethod)
		{
			DirectX::XMFLOAT3 value = offset;
			void* param = &value;
			mScriptClass->InvokeMethod(mInstance, mOnOriginShiftMethod, &param);
		}
	}

	bool ScriptInstance::InvokeOnEvent(const ScriptEvent& scriptEvent)
	{
		if (!mOnEventMethod)
			return false;

		void* param = (void*)&scriptEvent;
		MonoObject* result = mScriptClass->InvokeMethod(mInstance, mOnEventMethod, &param);

		if (!result)
			return false;

		return *(bool*)mono_object_unbox(result);
	}

	bool ScriptInstance::InvokeMethodByName(const std::string& methodName, ScriptFieldType argumentType, void* argument)
	{
		const auto& methods = mScriptClass->GetMethods();
		auto it = methods.find(methodName);
		if (it == methods.end())
			return false;

		if (it->second.ParameterType != argumentType)
			return false;

		void* params[] = { argument };
		mScriptClass->InvokeMethod(mInstance, it->second.Method, argumentType == ScriptFieldType::None ? nullptr : params);
		return true;
	}

	MonoObject* ScriptInstance::GetManagedObject()
	{
		MonoObject* managedObject = mono_gchandle_get_target(mInstance);

		return managedObject;
	}

	bool ScriptInstance::GetFieldValueInternal(const std::string& name, void* buffer)
	{
		const auto& fields = mScriptClass->GetFields();
		auto it = fields.find(name);

		if (it == fields.end())
			return nullptr;

		const ScriptField& field = it->second;
		void* result;
		MonoObject* monoObject = mono_gchandle_get_target(mInstance);
		mono_field_get_value(monoObject, field.ClassField, buffer);

		return true;
	}

	bool ScriptInstance::SetFieldValueInternal(const std::string& name, const void* value)
	{
		const auto& fields = mScriptClass->GetFields();
		auto it = fields.find(name);

		if (it == fields.end())
			return nullptr;

		const ScriptField& field = it->second;
		void* result;
		MonoObject* monoObject = mono_gchandle_get_target(mInstance);
		mono_field_set_value(monoObject, field.ClassField, (void*)value);

		return true;
	}

}