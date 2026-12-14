#include "tpch.h"
#include "ProjectSettingsPanel.h"

#include "../FontAwesome.h"
#include "imgui/imgui.h"

#include "Toast/Assets/AssetManager.h"

#include "Toast/ImGui/ImGuiHelpers.h"

#include "Toast/Renderer/Texture.h"

#include "Toast/Utils/PlatformUtils.h"

namespace Toast {

	void ProjectSettingsPanel::OnImGuiRender() 
	{
		if (!mOpen || !mContext)
			return;

		if (mFocusNext)
		{
			ImGui::SetWindowFocus();
			mFocusNext = false;
		}

		if (ImGui::Begin(ICON_TOASTER_COG " Project Settings", &mOpen))
		{
			DrawGameCursorSection();
		}
		ImGui::End();
	}

	void ProjectSettingsPanel::DrawGameCursorSection()
	{
		if (!ImGui::CollapsingHeader("Game Cursor", ImGuiTreeNodeFlags_DefaultOpen))
			return;

		GameCursorSettings cursor = mContext->GetGameCursor();
		bool changed = false;

		Ref<Texture2D> texture;
		const AssetMetadata* metadata = nullptr;
		if (cursor.TextureHandle != AssetHandle(0))
		{
			metadata = AssetManager::GetMetadata(cursor.TextureHandle);
			if (metadata && metadata->Type == AssetType::Texture2D)
				texture = AssetManager::GetAsset<Texture2D>(cursor.TextureHandle);
		}

		Texture* preview = texture ? (Texture*)texture.get() : TextureLibrary::Get("assets/textures/Checkerboard.png");
		ImGui::Image((ImTextureID)preview->GetID(), ImVec2(64.0f, 64.0f));

		if (ImGui::IsItemHovered() && !ImGui::GetDragDropPayload())
			ImGui::SetTooltip("Click to browse, or drop a texture from the Content Browser");

		if (ImGui::IsItemClicked())
		{
			const std::filesystem::path texturesDir = AssetManager::GetAssetDirectory() / "Textures";
			std::optional<std::string> filename = FileDialogs::OpenFile("Images (*.png;*.tga;*.bmp;*.tif;*.jpg)\0*.png;*.tga;*.bmp;*.tif;*.jpg;*.jpeg\0", texturesDir.string().c_str());

			if (filename && PickCursorTexture(*filename, cursor))
				changed = true;
		}

		if (ImGui::BeginDragDropTarget())
		{
			if (const ImGuiPayload* payload = ImGui::AcceptDragDropPayload("CONTENT_BROWSER_ITEM")) 
			{
				const std::filesystem::path relativePath = (const wchar_t*)payload->Data;

				if (PickCursorTexture(AssetManager::GetAssetDirectory() / relativePath, cursor))
					changed = true;
			}

			ImGui::EndDragDropTarget();
		}

		ImGui::SameLine();
		ImGui::BeginGroup();

		if (cursor.TextureHandle == AssetHandle(0))
		{
			ImGui::TextUnformatted("None");
			ImGui::TextDisabled("Default arrow. Click or drop a texture on the preview.");
		}
		else if (texture)
		{
			ImGui::TextUnformatted(metadata->FilePath.filename().string().c_str());
			ImGui::TextDisabled("%u x %u px", texture->GetWidth(), texture->GetHeight());
			ImGui::TextDisabled("Hotspot: %u x %u", cursor.HotspotX, cursor.HotspotY);

			ImGui::SameLine();
			if (ImGui::SmallButton("Hotspot..."))
				ImGui::OpenPopup("Cursor Hotspot");

			int size = (int)cursor.Size;
			ImGui::SetNextItemWidth(120.0f);
			if (ImGui::DragInt("Size", &size, 0.25f, 8, 256, "%d px", ImGuiSliderFlags_AlwaysClamp))
			{
				cursor.Size = (uint32_t)size;
				changed = true;
			}
		}
		else
		{
			ImGui::TextColored(ImVec4(1.0f, 0.6f, 0.2f, 1.0f), "Missing Texture");
			ImGui::TextDisabled("Handle %llu", (uint64_t)cursor.TextureHandle);
		}

		if (cursor.TextureHandle != AssetHandle(0) && ImGui::Button(ICON_TOASTER_TRASH_O " Clear"))
		{
			cursor = GameCursorSettings();
			changed = true;
		}

		ImGui::EndGroup();

		if(texture && ImGuiHelpers::HotspotEditorPopup("Cursor Hotspot", (ImTextureID)texture->GetID(), texture->GetWidth(), texture->GetHeight(), cursor.HotspotX, cursor.HotspotY, cursor.Size))
			changed = true;

		if (changed)
		{
			mContext->SetGameCursor(cursor);

			if (OnGameCursorChanged)
				OnGameCursorChanged();
		}
	}

	bool ProjectSettingsPanel::PickCursorTexture(const std::filesystem::path& path, GameCursorSettings& cursor)
	{
		if (AssetManager::GetAssetTypeFromPath(path) != AssetType::Texture2D)
		{
			TOAST_CORE_WARN("Game cursor: '%s' is not a texture", path.filename().string().c_str());
			return false;
		}

		const AssetHandle handle = AssetManager::ImportExternalAsset(path, "Textures");
		if (handle == AssetHandle(0))
			return false;

		cursor.TextureHandle = handle;
		cursor.HotspotX = 0;
		cursor.HotspotY = 0;

		return true;
	}

}