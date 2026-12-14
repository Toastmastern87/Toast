#include "tpch.h"
#include "WindowsWindow.h"

#include "Toast/Core/Application.h"
#include "Toast/Core/Input.h"

#include "Toast/Renderer/Renderer.h"

#include "Toast/Events/ApplicationEvent.h"
#include "Toast/Events/KeyEvent.h"
#include "Toast/Events/MouseEvent.h"

#include "imgui.h"

extern LRESULT ImGui_ImplWin32_WndProcHandler(HWND hWnd, UINT msg, WPARAM wParam, LPARAM lParam);

namespace Toast 
{
	static bool sWin32Initialized = false;

	HINSTANCE hInstance;

	static void Win32ErrorCallback(int error, const char* description) 
	{
		TOAST_CORE_ERROR("Win32 Error (%d): {%s}", error, description);
	}

	static HCURSOR CreateCursorFromRGBA(const uint8_t* rgba, uint32_t width, uint32_t height, uint32_t rowPitch, uint32_t hotspotX, uint32_t hotspotY)
	{
		BITMAPV5HEADER header = {};
		header.bV5Size = sizeof(BITMAPV5HEADER);
		header.bV5Width = (LONG)width;
		header.bV5Height = -(LONG)height;
		header.bV5Planes = 1;
		header.bV5BitCount = 32;
		header.bV5Compression = BI_BITFIELDS;
		header.bV5RedMask = 0x00FF0000;
		header.bV5GreenMask = 0x000000FF00;
		header.bV5BlueMask = 0x000000FF;
		header.bV5AlphaMask = 0xFF000000;

		void* dibPixels = nullptr;
		HBITMAP color = CreateDIBSection(nullptr, (BITMAPINFO*)&header, DIB_RGB_COLORS, &dibPixels, nullptr, 0);
		if (!color)
			return nullptr;

		const uint32_t maskStride = ((width + 15) / 16) * 2;
		std::vector<uint8_t> maskBits((size_t)maskStride * height, 0);

		uint8_t* dst = (uint8_t*)dibPixels;
		for (uint32_t y = 0; y < height; y++)
		{
			const uint8_t* src = rgba + (size_t)y * rowPitch;
			for (uint32_t x = 0; x < width; x++, src +=4, dst += 4)
			{
				dst[0] = src[2];
				dst[1] = src[1];
				dst[2] = src[0];
				dst[3] = src[3];

				if (src[3] < 128)
					maskBits[(size_t)y * maskStride + x / 8] |= (uint8_t)(0x80 >> (x % 8));
			}
		}

		HBITMAP mask = CreateBitmap((int)width, (int)height, 1, 1, maskBits.data());
		if (!mask)
		{
			DeleteObject(color);
			return nullptr;
		}

		ICONINFO info = {};
		info.fIcon = FALSE;
		info.xHotspot = hotspotX;
		info.yHotspot = hotspotY;
		info.hbmMask = mask;
		info.hbmColor = color;

		HCURSOR cursor = (HCURSOR)CreateIconIndirect(&info);

		DeleteObject(mask);
		DeleteObject(color);

		return cursor;
	}

	static std::vector<uint8_t> ResizeRGBA(const uint8_t* rgba, uint32_t width, uint32_t height, uint32_t rowPitch, uint32_t newWidth, uint32_t newHeight)
	{
		std::vector<uint8_t> result((size_t)newWidth * newHeight * 4);

		// Source pixels per output pixel
		const float scaleX = (float)width / (float)newWidth;
		const float scaleY = (float)height / (float)newHeight;

		for (uint32_t dy = 0; dy < newHeight; dy++)
		{
			const float sy0 = dy * scaleY;
			const float sy1 = sy0 + scaleY;

			for (uint32_t dx = 0; dx < newWidth; dx++)
			{
				const float sx0 = dx * scaleX;
				const float sx1 = sx0 + scaleX;

				float r = 0.0f, g = 0.0f, b = 0.0f, a = 0.0f, area = 0.0f;

				for (uint32_t sy = (uint32_t)sy0; sy < height && (float)sy < sy1; sy++)
				{
					const float coverY = std::min(sy1, (float)sy + 1.0f) - std::max(sy0, (float)sy);

					for (uint32_t sx = (uint32_t)sx0; sx < width && (float)sx < sx1; sx++)
					{
						const float coverX = std::min(sx1, (float)sx + 1.0f) - std::max(sx0, (float)sx);
						const float weight = coverX * coverY;

						const uint8_t* p = rgba + (size_t)sy * rowPitch + (size_t)sx * 4;
						const float alpha = p[3] * weight;

						r += p[0] * alpha;
						g += p[1] * alpha;
						b += p[2] * alpha;
						a += alpha;
						area += weight;
					}
				}

				uint8_t* out = &result[((size_t)dy * newWidth + dx) * 4];

				if (a > 0.0f)
				{
					out[0] = (uint8_t)std::min(r / a + 0.5f, 255.0f);
					out[1] = (uint8_t)std::min(g / a + 0.5f, 255.0f);
					out[2] = (uint8_t)std::min(b / a + 0.5f, 255.0f);
				}
				else
					out[0] = out[1] = out[2] = 0;

				out[3] = (uint8_t)std::min(a / area + 0.5f, 255.0f);
			}
		}

		return result;
	}

	WindowsWindow::WindowsWindow(const WindowProps& props) 
	{
		TOAST_PROFILE_FUNCTION();

		Init(props);
	}

	WindowsWindow::~WindowsWindow()
	{
		TOAST_PROFILE_FUNCTION();

		Shutdown();
	}

	void WindowsWindow::Init(const WindowProps& props) 
	{
		TOAST_PROFILE_FUNCTION();

		mData.Title = props.Title;
		mData.Width = props.Width;
		mData.Height = props.Height;

		TOAST_CORE_INFO("Creating window %s %dx%d", props.Title.c_str(), props.Width, props.Height);

		hInstance = GetModuleHandle(0);

		WNDCLASSEX wc = {};
		wc.lpfnWndProc = WindowProc;
		wc.style = CS_CLASSDC;
		wc.hInstance = hInstance;
		wc.lpszClassName = "Toast Win32 Window";
		wc.hbrBackground = (HBRUSH)GetStockObject(BLACK_BRUSH);
		wc.hCursor = LoadCursor(NULL, IDC_ARROW);
		wc.hIcon = LoadIcon(NULL, IDI_WINLOGO);
		wc.hIconSm = wc.hIcon;
		wc.cbClsExtra = 0;
		wc.cbWndExtra = sizeof(WindowData*);
		wc.lpszMenuName = NULL;
		wc.cbSize = sizeof(WNDCLASSEX);

		wc.hIcon = (HICON)LoadImage(
			nullptr,
			props.IconStr.c_str(),// File path to your .ico
			IMAGE_ICON,
			32,                   // Desired icon width
			32,                   // Desired icon height
			LR_LOADFROMFILE | LR_DEFAULTCOLOR
		);

		if (!wc.hIcon)
		{
			// Grab the error code
			DWORD error = GetLastError();

			// Format a readable error message
			LPVOID lpMsgBuf = nullptr;
			FormatMessage(
				FORMAT_MESSAGE_ALLOCATE_BUFFER | FORMAT_MESSAGE_FROM_SYSTEM | FORMAT_MESSAGE_IGNORE_INSERTS,
				nullptr,
				error,
				MAKELANGID(LANG_NEUTRAL, SUBLANG_DEFAULT),
				(LPTSTR)&lpMsgBuf,
				0,
				nullptr
			);

			// lpMsgBuf now points to a string with the error text.
			// You can log it, display it in a MessageBox, etc. For example:
			if (lpMsgBuf)
			{
				MessageBox(nullptr, (LPCTSTR)lpMsgBuf, TEXT("LoadImage Failed"), MB_OK | MB_ICONERROR);

				// Free the buffer allocated by FormatMessage
				LocalFree(lpMsgBuf);
			}
		}

		if (!wc.hIcon)
			TOAST_CORE_CRITICAL("Icon not loaded correctly");

		if (!RegisterClassEx(&wc)) 
		{
			TOAST_CORE_ERROR("Could not initialize the window class!");
		}

		mWin32Window = CreateWindow(wc.lpszClassName, mData.Title.c_str(), WS_POPUP, 0, 0, mData.Width, mData.Height, NULL, NULL, wc.hInstance, NULL);

		if (!sWin32Initialized)
		{
			TOAST_CORE_ASSERT(mWin32Window, "Could not initialize Win32!");

			sWin32Initialized = true;
		}

		SetWindowLongPtr(mWin32Window, 0, (LONG_PTR)&mData);
		ShowWindow(mWin32Window, SW_SHOWDEFAULT);
		UpdateWindow(mWin32Window);
		SetFocus(mWin32Window);

		mData.IsInitialized = true;
	}

	void WindowsWindow::Shutdown() 
	{
		TOAST_PROFILE_FUNCTION();

		DestroyWindow(mWin32Window);

		if (mData.GameCursor)
			DestroyCursor(mData.GameCursor);
	}

	void WindowsWindow::OnUpdate()
	{
		TOAST_PROFILE_FUNCTION();

		MSG message;

		if (mData.DragOngoing)
		{
			while (ShowCursor(false) >= 0) {}

			POINT currentPos;
			GetCursorPos(&currentPos);

			mData.DeltaDrag.x += (currentPos.x - mData.DragStartPos.x);
			mData.DeltaDrag.y += (currentPos.y - mData.DragStartPos.y);

			SetCursorPos(mData.DragStartPos.x, mData.DragStartPos.y);
		}
		else 
		{
			mData.DragStartPos = { 0, 0 };
			mData.DeltaDrag = { 0, 0 };

			while (ShowCursor(true) < 0) {}
		}

		while (PeekMessage(&message, NULL, 0, 0, PM_REMOVE) > 0)
		{
			TranslateMessage(&message);
			DispatchMessage(&message);
		}

		RenderCommand::SwapBuffers(mData.VSync);
	}

	void WindowsWindow::SetVSync(bool enabled)
	{
		mData.VSync = enabled;
	}

	bool WindowsWindow::IsVSync() const 
	{
		return mData.VSync;
	}

	void WindowsWindow::SetTitle(const std::string& title)
	{
		mData.Title = title;
		SetWindowText(mWin32Window, mData.Title.c_str());
	}

	void WindowsWindow::SetIcon(const std::string& iconPath)
	{
		HICON hIcon = (HICON)LoadImage(
			nullptr,              
			iconPath.c_str(),      
			IMAGE_ICON,
			32,                    // Width
			32,                    // Height
			LR_LOADFROMFILE | LR_DEFAULTCOLOR
		);

		if (!hIcon)
			hIcon = LoadIcon(nullptr, IDI_WINLOGO);

		// Set the large icon
		SendMessage(mWin32Window, WM_SETICON, ICON_BIG, (LPARAM)hIcon);
	}

	void WindowsWindow::SetDragOnGoing(bool drag)
	{
		if (!mData.DragOngoing && drag)
		{
			POINT currentPos;
			GetCursorPos(&currentPos);
			mData.DragStartPos = currentPos;
		}

		mData.DragOngoing = drag; 
	}

	void WindowsWindow::SetGameCursorActive(bool active)
	{
		if (mData.GameCursorActive == active)
			return;

		mData.GameCursorActive = active;

		if (ImGui::GetCurrentContext())
		{
			ImGuiIO& io = ImGui::GetIO();
			if (active)
				io.ConfigFlags |= ImGuiConfigFlags_NoMouseCursorChange;
			else
				io.ConfigFlags &= ~ImGuiConfigFlags_NoMouseCursorChange;
		}

		RefreshCursor();
	}

	bool WindowsWindow::SetGameCursorImage(const uint8_t* rgba, uint32_t width, uint32_t height, uint32_t rowPitch, uint32_t hotspotX, uint32_t hotspotY, uint32_t size)
	{
		if(!rgba || width == 0 || height == 0 || rowPitch < width * 4)
		{
			TOAST_CORE_WARN("Game cursor: invalid image data (%ux%u, row pitch %u)", width, height, rowPitch);
			return false;
		}

		hotspotX = std::min(hotspotX, width - 1);
		hotspotY = std::min(hotspotY, height - 1);

		const uint32_t longest = std::max(width, height);
		if (size == 0)
			size = longest;
		size = std::min(size, 256u);

		const uint32_t cursorWidth = std::max(1u, (width * size + longest / 2) / longest);
		const uint32_t cursorHeight = std::max(1u, (height * size + longest / 2) / longest);

		const uint32_t cursorHotspotX = std::min((uint32_t)((hotspotX + 0.5f) * cursorWidth / width), cursorWidth - 1);
		const uint32_t cursorHotspotY = std::min((uint32_t)((hotspotY + 0.5f) * cursorHeight / height), cursorHeight - 1);

		HCURSOR cursor = nullptr;
		if (cursorWidth == width && cursorHeight == height)
		{
			cursor = CreateCursorFromRGBA(rgba, width, height, rowPitch, cursorHotspotX, cursorHotspotY);
		}
		else
		{
			const std::vector<uint8_t> resized = ResizeRGBA(rgba, width, height, rowPitch, cursorWidth, cursorHeight);
			cursor = CreateCursorFromRGBA(resized.data(), cursorWidth, cursorHeight, cursorWidth * 4, cursorHotspotX, cursorHotspotY);
		}

		if (!cursor)
		{
			TOAST_CORE_ERROR("Game cursor: could not create a %ux%u cursor (error %lu)", cursorWidth, cursorHeight, GetLastError());
			return false;
		}

		HCURSOR previous = mData.GameCursor;
		mData.GameCursor = cursor;
		RefreshCursor();

		if (previous)
			DestroyCursor(previous);

		return true;
	}

	void WindowsWindow::ClearGameCursorImage()
	{
		if (!mData.GameCursor)
			return;

		HCURSOR previous = mData.GameCursor;
		mData.GameCursor = nullptr;
		RefreshCursor();

		DestroyCursor(previous);
	}

	void WindowsWindow::RefreshCursor()
	{
		POINT pos;
		if(GetCursorPos(&pos) && WindowFromPoint(pos) == mWin32Window)
			SendMessage(mWin32Window, WM_SETCURSOR, (WPARAM)mWin32Window, MAKELPARAM(HTCLIENT, WM_MOUSEMOVE));
	}

	LRESULT CALLBACK WindowsWindow::WindowProc(HWND hWnd, UINT msg, WPARAM wParam, LPARAM lParam)
	{
		LRESULT result = NULL;

		if (ImGui_ImplWin32_WndProcHandler(hWnd, msg, wParam, lParam))
			return true;

		switch (msg)
		{
			case WM_SIZE: 
			{
				WindowData* data = (WindowData*)GetWindowLongPtr(hWnd, 0);
				if (data)
				{
					data->Width = LOWORD(lParam);
					data->Height = HIWORD(lParam);

					WindowResizeEvent event((UINT)LOWORD(lParam), (UINT)HIWORD(lParam));
					data->EventCallback(event);
				}

				break;
			}
			case WM_CLOSE:
			case WM_DESTROY:
			{
				WindowData* data = (WindowData*)GetWindowLongPtr(hWnd, 0);

				WindowCloseEvent event;
				data->EventCallback(event);
				break;
			}
			case WM_KEYUP:
			{
				WindowData* data = (WindowData*)GetWindowLongPtr(hWnd, 0);

				KeyReleasedEvent event(static_cast<KeyCode>(wParam));
				data->EventCallback(event);
				break;
			}
			case WM_CHAR:
			{
				WindowData* data = (WindowData*)GetWindowLongPtr(hWnd, 0);

				KeyTypedEvent event(static_cast<KeyCode>(wParam));
				data->EventCallback(event);
				break;
			}
			case WM_KEYDOWN:
			{
				WindowData* data = (WindowData*)GetWindowLongPtr(hWnd, 0);
				int repeatCount = (lParam & 0xffff);

				KeyPressedEvent event(static_cast<KeyCode>(wParam), repeatCount);
				data->EventCallback(event);
				break;
			}
			case WM_MOUSEMOVE:
			{
				WindowData* data = (WindowData*)GetWindowLongPtr(hWnd, 0);

				MouseMovedEvent event((float)GET_X_LPARAM(lParam), (float)GET_Y_LPARAM(lParam));
				data->EventCallback(event) ;

				break;
			}
			case WM_MOUSEWHEEL:
			{
				WindowData* data = (WindowData*)GetWindowLongPtr(hWnd, 0);

				MouseScrolledEvent event((float)GET_WHEEL_DELTA_WPARAM(wParam) / (float)WHEEL_DELTA);
				data->EventCallback(event);
				break;
			}
			case WM_LBUTTONDOWN:
			{
				WindowData* data = (WindowData*)GetWindowLongPtr(hWnd, 0);

				MouseButtonPressedEvent event(static_cast<MouseCode>(VK_LBUTTON));
				data->EventCallback(event);
				break;
			}
			case WM_LBUTTONUP:
			{
				WindowData* data = (WindowData*)GetWindowLongPtr(hWnd, 0);

				data->DragOngoing = false;

				MouseButtonReleasedEvent event(static_cast<MouseCode>(VK_LBUTTON));
				data->EventCallback(event);
				break;
			}
			case WM_MBUTTONDOWN:
			{
				WindowData* data = (WindowData*)GetWindowLongPtr(hWnd, 0);

				MouseButtonPressedEvent event(static_cast<MouseCode>(VK_MBUTTON));
				data->EventCallback(event);
				break;
			}
			case WM_MBUTTONUP:
			{
				WindowData* data = (WindowData*)GetWindowLongPtr(hWnd, 0);

				MouseButtonReleasedEvent event(static_cast<MouseCode>(VK_MBUTTON));
				data->EventCallback(event);
				break;
			}
			case WM_RBUTTONDOWN:
			{
				WindowData* data = (WindowData*)GetWindowLongPtr(hWnd, 0);

				MouseButtonPressedEvent event(static_cast<MouseCode>(VK_RBUTTON));
				data->EventCallback(event);
				break;
			}
			case WM_RBUTTONUP:
			{
				WindowData* data = (WindowData*)GetWindowLongPtr(hWnd, 0);

				MouseButtonReleasedEvent event(static_cast<MouseCode>(VK_RBUTTON));
				data->EventCallback(event);
				break;
			}
			case WM_SETCURSOR: 
			{
				WindowData* data = (WindowData*)GetWindowLongPtr(hWnd, 0);

				if (data && data->GameCursorActive && LOWORD(lParam) == HTCLIENT)
				{
					SetCursor(data->GameCursor ? data->GameCursor : LoadCursor(NULL, IDC_ARROW));
					result = TRUE;
				}
				else
					result = DefWindowProc(hWnd, msg, wParam, lParam);

				break;
			}
			default:
				result = DefWindowProc(hWnd, msg, wParam, lParam);
		}

		return result; 
	}
}