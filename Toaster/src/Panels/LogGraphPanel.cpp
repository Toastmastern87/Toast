#include "LogGraphPanel.h"

#include "../FontAwesome.h"

#include <charconv>
#include <fstream>

namespace {

	void SplitCSVLine(const std::string& line, std::vector<std::string>& outFields) 
	{
		outFields.clear();

		size_t start = 0;

		while (true)
		{
			const size_t comma = line.find(',', start);

			if (comma == std::string::npos)
			{
				outFields.push_back(line.substr(start));
				break;
			}

			outFields.push_back(line.substr(start, comma - start));
			start = comma + 1;
		}
	}

}

namespace Toast {

	void LogGraphPanel::OnImGuiRender() 
	{
		if (!mOpen)
		{
			mWasOpen = false;
			return;
		}

		if (!mWasOpen)
		{
			RefreshFileList();
			mWasOpen = true;
		}

		ImGui::Begin(ICON_TOASTER_LINE_CHART" Log Graph", &mOpen);

		if (ImGui::Button("Refresh"))
			RefreshFileList();

		ImGui::SameLine();

		ImGui::Text("%d log(s)", (int)mLogFiles.size());

		if (mLogFiles.empty())
			ImGui::TextUnformatted("No .csv files in 'logs'.");
		else
		{
			const std::string preview = mSelectedLog.empty() ? "Select a log..." : mSelectedLog.filename().string();

			ImGui::SetNextItemWidth(-1.0f);

			if (ImGui::BeginCombo("##logfile", preview.c_str()))
			{
				for (const std::filesystem::path& file : mLogFiles)
				{
					const std::string label = file.filename().string();
					const bool selected = (file == mSelectedLog);

					if (ImGui::Selectable(label.c_str(), selected))
						mSelectedLog = file;

					if (selected)
						ImGui::SetItemDefaultFocus();
				}

				ImGui::EndCombo();
			}

			if (mSelectedLog != mLoadedLog)
				LoadSelected();

			if (!mLoadError.empty())
				ImGui::TextColored(ImVec4(1.0f, 0.4f, 0.4f, 1.0f), "%s", mLoadError.c_str());
			else if (!mLoadedLog.empty())
			{
				ImGui::Text("%d rows, %d columns", (int)RowCount(), (int)mColumnNames.size());

				for (size_t i = 0; i < mColumnNames.size(); ++i) 
				{
					if (i > 0)
						ImGui::SameLine();

					ImGui::TextUnformatted(mColumnNames[i].c_str());
				}

				if (mSkippedRows > 0)
					ImGui::TextColored(ImVec4(1.0f, 0.8f, 0.3f, 1.0f), "%d malformed row(s) skipped", mSkippedRows);

				if (mColumnNames.size() >= 2)
				{
					const ImGuiStyle& style = ImGui::GetStyle();
					const float labelWidth = ImGui::CalcTextSize("X").x + style.ItemInnerSpacing.x;
					const float comboWidth = (ImGui::GetContentRegionAvail().x - 2.0f * labelWidth - style.ItemSpacing.x) * 0.5f;

					ImGui::AlignTextToFramePadding();
					ImGui::TextUnformatted("X");
					ImGui::SameLine(0.0f, style.ItemInnerSpacing.x);
					ImGui::SetNextItemWidth(comboWidth);

					if (ImGui::BeginCombo("##XAxis", mColumnNames[mXColumn].c_str()))
					{
						for (int i = 0; i < (int)mColumnNames.size(); ++i)
						{
							if(ImGui::Selectable(mColumnNames[i].c_str(), i == mXColumn))
								mXColumn = i;
						}

						ImGui::EndCombo();
					}

					ImGui::SameLine();

					ImGui::TextUnformatted("Y");
					ImGui::SameLine(0.0f, style.ItemInnerSpacing.x);
					ImGui::SetNextItemWidth(comboWidth);

					if (ImGui::BeginCombo("##YAxis", mColumnNames[mYColumn].c_str()))
					{
						for (int i = 0; i < (int)mColumnNames.size(); ++i)
						{
							if (ImGui::Selectable(mColumnNames[i].c_str(), i == mYColumn))
								mYColumn = i;
						}

						ImGui::EndCombo();
					}

					const ImVec2 available = ImGui::GetContentRegionAvail();

					if (available.x > 64.0f && available.y > 64.0f && RowCount() >= 2)
					{
						const ImVec2 origin = ImGui::GetCursorScreenPos();
						const ImVec2 plotSize = ImVec2(available.x, available.y - 24.0f);

						ImGui::Dummy(plotSize);

						ImDrawList* drawList = ImGui::GetWindowDrawList();

						const ImVec2 plotMax = ImVec2(origin.x + plotSize.x, origin.y + plotSize.y);

						drawList->AddRectFilled(origin, plotMax, ImGui::GetColorU32(ImGuiCol_FrameBg));
						drawList->AddRect(origin, plotMax, ImGui::GetColorU32(ImGuiCol_Border));

						const float xMin = mColumnMin[mXColumn];
						const float xMax = mColumnMax[mXColumn];
						const float yMin = mColumnMin[mYColumn];
						const float yMax = mColumnMax[mYColumn];

						const float xSpan = (xMax > xMin) ? (xMax - xMin) : 1.0f;
						const float ySpan = (yMax > yMin) ? (yMax - yMin) : 1.0f;

						const std::vector<float>& xValues = mColumns[mXColumn];
						const std::vector<float>& yValues = mColumns[mYColumn];

						const int rowCount = (int)RowCount();
						const int stride = std::max(1, rowCount / (int)plotSize.x);

						mPlotPoints.clear();

						for (int i = 0; i < rowCount; i += stride)
						{
							const float nx = (xValues[i] - xMin) / xSpan;
							const float ny = (yValues[i] - yMin) / ySpan;

							mPlotPoints.push_back(ImVec2(origin.x + nx * plotSize.x, origin.y + (1.0f - ny) * plotSize.y));
						}

						if (((rowCount - 1) % stride) != 0)
						{
							const float nx = (xValues[rowCount - 1] - xMin) / xSpan;
							const float ny = (yValues[rowCount - 1] - yMin) / ySpan;

							mPlotPoints.push_back(ImVec2(origin.x + nx * plotSize.x, origin.y + (1.0f - ny) * plotSize.y));
						}

						drawList->AddPolyline(mPlotPoints.data(), (int)mPlotPoints.size(), ImGui::GetColorU32(ImGuiCol_PlotLines), ImDrawFlags_None, 1.5f);

						ImGui::Text("X %s  %.1f .. %.1f     Y %s  %.1f .. %.1f", mColumnNames[mXColumn].c_str(), xMin, xMax, mColumnNames[mYColumn].c_str(), yMin, yMax);
					}
				}
			}
		}

		ImGui::End();
	}

	void LogGraphPanel::RefreshFileList()
	{
		mLogFiles.clear();

		const std::filesystem::path directory = "logs";

		std::error_code ec;
		if (!std::filesystem::exists(directory, ec))
			return;

		for (const auto& entry : std::filesystem::directory_iterator(directory, ec))
		{
			if (!entry.is_regular_file())
				continue;

			std::string extension = entry.path().extension().string();
			std::transform(extension.begin(), extension.end(), extension.begin(), [](unsigned char c) { return (char)std::tolower(c); });

			if (extension != ".csv")
				continue;

			mLogFiles.push_back(entry.path());
		}

		std::sort(mLogFiles.begin(), mLogFiles.end(), [](const std::filesystem::path& a, const std::filesystem::path& b)
			{
				std::error_code timeEc;
				return std::filesystem::last_write_time(a, timeEc) > std::filesystem::last_write_time(b, timeEc);
			});

		if (!mSelectedLog.empty() && std::find(mLogFiles.begin(), mLogFiles.end(), mSelectedLog) == mLogFiles.end())
			mSelectedLog.clear();
	}

	void LogGraphPanel::LoadSelected()
	{
		mColumnNames.clear();
		mColumns.clear();
		mLoadError.clear();
		mSkippedRows = 0;
		mLoadedLog = mSelectedLog;

		if (mSelectedLog.empty())
			return;

		std::ifstream file(mSelectedLog);

		if(!file.is_open())
		{
			mLoadError = "Failed to open " + mSelectedLog.string();
			return;
		}

		std::string line;

		if (!std::getline(file, line) || line.empty())
		{
			mLoadError = "Empty file";
			return;
		}

		SplitCSVLine(line, mColumnNames);
		mColumns.resize(mColumnNames.size());

		std::vector<std::string> fields;

		while (std::getline(file, line)) 
		{
			if (line.empty())
				continue;

			SplitCSVLine(line, fields);

			if (fields.size() != mColumnNames.size())
			{
				mSkippedRows++;
				continue;
			}

			bool parsed = true;
			float values[32];

			for (size_t i = 0; i < fields.size() && i < 32; ++i)
			{
				const char* begin = fields[i].data();
				const char* end = begin + fields[i].size();

				std::from_chars_result result = std::from_chars(begin, end, values[i]);

				if(result.ec != std::errc() || result.ptr != end)
				{
					parsed = false;
					break;
				}
			}

			if (!parsed || fields.size() > 32) 
			{
				mSkippedRows++;
				continue;
			}

			for(size_t i = 0; i < fields.size(); ++i)
				mColumns[i].push_back(values[i]);
		}

		ComputeColumnRanges();
	}

	void LogGraphPanel::ComputeColumnRanges()
	{
		mColumnMin.assign(mColumns.size(), 0.0f);
		mColumnMax.assign(mColumns.size(), 0.0f);

		for (size_t c = 0; c < mColumns.size(); ++c)
		{
			if (mColumns[c].empty())
				return;

			const auto range = std::minmax_element(mColumns[c].begin(), mColumns[c].end());

			mColumnMin[c] = *range.first;
			mColumnMax[c] = *range.second;
		}

		const int columnCount = (int)mColumnNames.size();

		mXColumn = columnCount > 0 ? std::min(mXColumn, columnCount - 1) : 0;
		mYColumn = columnCount > 0 ? std::min(mYColumn, columnCount - 1) : 0;
	}

}