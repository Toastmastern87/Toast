#pragma once

#include "Toast/Project/Project.h"

namespace Toast {

	class ProjectSettingsPanel 
	{
	public:
		ProjectSettingsPanel() = default;
		~ProjectSettingsPanel() = default;

		void SetContext(Project* project) { mContext = project; }
		void OnImGuiRender();

		void Open() { mOpen = true; mFocusNext = true; };

		std::function<void()> OnGameCursorChanged;
	private:
		void DrawGameCursorSection();
		bool PickCursorTexture(const std::filesystem::path& path, GameCursorSettings& cursor);
	private:
		Project* mContext = nullptr;

		bool mOpen = false;
		bool mFocusNext = false;
	};

}