#pragma once

#include "imgui/imgui.h"

#include <filesystem>
#include <string>
#include <vector>

namespace Toast {

	class LogGraphPanel 
	{
	public:
		void OnImGuiRender();

		bool IsOpen() const { return mOpen; }
		void SetOpen(bool open) { mOpen = open; }
	private:
		void RefreshFileList();

		void LoadSelected();

		size_t RowCount() const { return mColumns.empty() ? 0 : mColumns[0].size(); }

		void ComputeColumnRanges();
	private:
		bool mOpen = false;
		bool mWasOpen = false;

		std::vector<std::filesystem::path> mLogFiles;
		std::filesystem::path mSelectedLog;

		std::vector<std::string> mColumnNames;
		std::vector<std::vector<float>> mColumns;
		std::filesystem::path mLoadedLog;
		std::string mLoadError;
		int mSkippedRows = 0;

		std::vector<float> mColumnMin;
		std::vector<float> mColumnMax;
		std::vector<ImVec2> mPlotPoints;
		int mXColumn = 0;
		int mYColumn = 1;
	};

}