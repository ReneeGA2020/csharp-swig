// Copyright (c) 2023-2026 the rbfx project.
// This work is licensed under the terms of the MIT license.
// For a copy, see <https://opensource.org/licenses/MIT> or the accompanying LICENSE file.

#if URHO3D_RMLUI
#include "Urho3D/RmlUI/RmlUI.h"

#include "Urho3D/RmlUI/RmlUIComponent.h"
#include "Urho3D/Script/Script.h"

#include <EASTL/shared_ptr.h>
#include <RmlUi/Core.h>

namespace Urho3D
{

typedef void(SWIGSTDCALL* GetterCallback)(void*, Variant*);
typedef void(SWIGSTDCALL* SetterCallback)(void*, const Variant*);
typedef void(SWIGSTDCALL* EventCallback)(void*, const VariantVector*);

namespace
{

using CodeClickCallback = int(SWIGSTDCALL*)(void*, const char*);
using CodePointerCallback = int(SWIGSTDCALL*)(void*, int, int, int, int, const char*, int);
using CodeLayoutCallback = void(SWIGSTDCALL*)(void*);

/// A managed document owns this listener and observes the native document.
class CodeDocument final : public RefCounted, public Rml::EventListener
{
public:
    CodeDocument(RmlUI* ui, Rml::ElementDocument* document, CodeClickCallback callback,
        CodePointerCallback pointerCallback, CodeLayoutCallback layoutCallback, void* userData)
        : ui_(ui), document_(document->GetObserverPtr()), callback_(callback), pointerCallback_(pointerCallback),
          layoutCallback_(layoutCallback), userData_(userData)
    {
        document->AddEventListener("click", this);
        ui->OnPointerEvent.Subscribe(this, &CodeDocument::OnPointer);
        ui->OnUpdated.Subscribe(this, &CodeDocument::OnLayout);
    }

    ~CodeDocument() override
    {
        if (ui_)
        {
            ui_->OnPointerEvent.Unsubscribe(this);
            ui_->OnUpdated.Unsubscribe(this);
        }
        if (auto* document = GetDocument())
        {
            document->RemoveEventListener("click", this);
            document->Close();
        }
    }

    Rml::ElementDocument* GetDocument() const
    {
        return static_cast<Rml::ElementDocument*>(document_.get());
    }

    Rml::Element* Find(const char* id) const
    {
        auto* document = GetDocument();
        return document && !closing_ ? (*id ? document->GetElementById(id) : document) : nullptr;
    }

    void Destroy()
    {
        closing_ = true;
        if (dispatchDepth_ == 0)
            delete this;
    }

    void ProcessEvent(Rml::Event& event) override
    {
        ++dispatchDepth_;
        for (auto* element = event.GetTargetElement(); element && !closing_; element = element->GetParentNode())
        {
            const auto id = element->GetId();
            if (!id.empty() && callback_(userData_, id.c_str()))
                break;
            if (element == GetDocument())
                break;
        }
        --dispatchDepth_;
        if (closing_ && dispatchDepth_ == 0)
            delete this;
    }

    void OnPointer(RmlPointerEvent& args)
    {
        if (closing_ || args.handled_ || !GetDocument())
            return;
        Rml::String id;
        if (args.target_ && args.target_->GetOwnerDocument() == GetDocument())
        {
            for (auto* element = args.target_; element && element != GetDocument(); element = element->GetParentNode())
            {
                // RmlUi owns the mouse-operated scrollbar subtrees.
                if (args.id_ == 0 && !args.routed_ && args.phase_ == RmlPointerPhase::Down
                    && (element->GetTagName() == "scrollbarvertical" || element->GetTagName() == "scrollbarhorizontal"))
                    return;
                id = element->GetId();
                if (!id.empty())
                    break;
            }
        }
        ++dispatchDepth_;
        if (pointerCallback_(userData_, static_cast<int>(args.phase_), args.id_, args.position_.x_, args.position_.y_,
            id.c_str(), args.routed_ ? 1 : 0))
            args.handled_ = true;
        --dispatchDepth_;
        if (closing_ && dispatchDepth_ == 0)
            delete this;
    }

    void OnLayout()
    {
        if (closing_ || !GetDocument())
            return;
        ++dispatchDepth_;
        layoutCallback_(userData_);
        --dispatchDepth_;
        if (closing_ && dispatchDepth_ == 0)
            delete this;
    }

private:
    WeakPtr<RmlUI> ui_;
    Rml::ObserverPtr<Rml::Element> document_;
    CodeClickCallback callback_{};
    CodePointerCallback pointerCallback_{};
    CodeLayoutCallback layoutCallback_{};
    void* userData_{};
    unsigned dispatchDepth_{};
    bool closing_{};
};

} // namespace

RmlUIComponent::GetterFunc WrapCSharpHandler(GetterCallback callback, void* callbackHandle)
{
    const ea::shared_ptr<void> callbackHandlePtr(callbackHandle,
        [](void* handle)
    {
        if (handle)
            Script::GetRuntimeApi()->FreeGCHandle(handle);
    });

    return [=](Variant& variant)
    {
        callback(callbackHandlePtr.get(), &variant);
    };
}

RmlUIComponent::SetterFunc WrapCSharpHandler(SetterCallback callback, void* callbackHandle)
{
    const ea::shared_ptr<void> callbackHandlePtr(callbackHandle,
        [](void* handle)
    {
        if (handle)
            Script::GetRuntimeApi()->FreeGCHandle(handle);
    });

    return [=](const Variant& variant)
    {
        callback(callbackHandlePtr.get(), &variant);
    };
}

RmlUIComponent::EventFunc WrapCSharpHandler(EventCallback callback, void* callbackHandle)
{
    const ea::shared_ptr<void> callbackHandlePtr(callbackHandle,
        [](void* handle)
        {
        if (handle)
            Script::GetRuntimeApi()->FreeGCHandle(handle);
    });

    return [=](const VariantVector& args)
    {
        callback(callbackHandlePtr.get(), &args);
    };
}
extern "C"
{
    URHO3D_EXPORT_API CodeDocument* SWIGSTDCALL Urho3D_RmlCodeDocument_Create(
        RmlUI* ui, const char* markup, const char* sourceUrl, CodeClickCallback callback,
        CodePointerCallback pointerCallback, CodeLayoutCallback layoutCallback, void* userData)
    {
        auto* document = ui->GetRmlContext()->LoadDocumentFromMemory(markup, sourceUrl);
        return document ? new CodeDocument(ui, document, callback, pointerCallback, layoutCallback, userData) : nullptr;
    }

    URHO3D_EXPORT_API void SWIGSTDCALL Urho3D_RmlCodeDocument_Destroy(CodeDocument* document)
    {
        document->Destroy();
    }

    URHO3D_EXPORT_API int SWIGSTDCALL Urho3D_RmlCodeDocument_Show(CodeDocument* owner, int visible)
    {
        auto* document = owner->GetDocument();
        if (!document)
            return 0;
        if (visible)
            document->Show(Rml::ModalFlag::None, Rml::FocusFlag::None);
        else
            document->Hide();
        return 1;
    }

    URHO3D_EXPORT_API int SWIGSTDCALL Urho3D_RmlCodeDocument_Append(
        CodeDocument* owner, const char* parentId, const char* id, const char* tag)
    {
        auto* parent = owner->Find(parentId);
        if (!parent || owner->Find(id))
            return 0;
        auto element = owner->GetDocument()->CreateElement(tag);
        if (!element)
            return 0;
        element->SetId(id);
        return parent->AppendChild(ea::move(element)) != nullptr;
    }

    URHO3D_EXPORT_API int SWIGSTDCALL Urho3D_RmlCodeDocument_Remove(CodeDocument* owner, const char* id)
    {
        auto* element = owner->Find(id);
        if (!element || !element->GetParentNode() || element == owner->GetDocument())
            return 0;
        element->GetParentNode()->RemoveChild(element);
        return 1;
    }

    URHO3D_EXPORT_API int SWIGSTDCALL Urho3D_RmlCodeDocument_SetProperty(
        CodeDocument* owner, const char* id, const char* name, const char* value)
    {
        auto* element = owner->Find(id);
        if (!element)
            return 0;
        if (!value)
        {
            element->RemoveProperty(name);
            return 1;
        }
        return element->SetProperty(name, value);
    }

    URHO3D_EXPORT_API int SWIGSTDCALL Urho3D_RmlCodeDocument_SetAttribute(
        CodeDocument* owner, const char* id, const char* name, const char* value)
    {
        auto* element = owner->Find(id);
        if (!element)
            return 0;
        if (value)
            element->SetAttribute(name, Rml::String(value));
        else
            element->RemoveAttribute(name);
        return 1;
    }

    URHO3D_EXPORT_API int SWIGSTDCALL Urho3D_RmlCodeDocument_SetText(
        CodeDocument* owner, const char* id, const char* text)
    {
        auto* element = owner->Find(id);
        if (!element)
            return 0;
        element->SetInnerRML("");
        if (*text)
            element->AppendChild(owner->GetDocument()->CreateTextNode(text));
        return 1;
    }

    URHO3D_EXPORT_API int SWIGSTDCALL Urho3D_RmlCodeDocument_GetOffset(
        CodeDocument* owner, const char* id, float* x, float* y)
    {
        auto* element = owner->Find(id);
        if (!element)
            return 0;
        const auto offset = element->GetAbsoluteOffset(Rml::BoxArea::Border);
        *x = offset.x;
        *y = offset.y;
        return 1;
    }

    URHO3D_EXPORT_API int SWIGSTDCALL Urho3D_RmlCodeDocument_GetOpacity(
        CodeDocument* owner, const char* id, float* opacity)
    {
        auto* element = owner->Find(id);
        if (!element)
            return 0;
        *opacity = element->GetComputedValues().opacity();
        return 1;
    }

    URHO3D_EXPORT_API int SWIGSTDCALL Urho3D_RmlCodeDocument_AnimateOpacity(
        CodeDocument* owner, const char* id, float opacity, float duration, int easing, int hasStart, float start)
    {
        auto* element = owner->Find(id);
        if (!element || easing < 0 || easing > 3)
            return 0;
        const auto direction = easing == 1 ? Rml::Tween::In : easing == 3 ? Rml::Tween::InOut : Rml::Tween::Out;
        const Rml::Tween tween{easing == 0 ? Rml::Tween::Linear : Rml::Tween::Cubic, direction};
        const Rml::Property target{opacity, Rml::Unit::NUMBER};
        const Rml::Property startValue{start, Rml::Unit::NUMBER};
        return element->Animate("opacity", target, duration, tween, 1, false, 0.0f, hasStart ? &startValue : nullptr);
    }

    URHO3D_EXPORT_API int SWIGSTDCALL Urho3D_RmlCodeDocument_AnimateProperty(
        CodeDocument* owner, const char* id, const char* name, const char* value, float duration, int easing)
    {
        auto* element = owner->Find(id);
        if (!element || easing < 0 || easing > 3)
            return 0;
        Rml::PropertyDictionary properties;
        if (!Rml::StyleSheetSpecification::ParsePropertyDeclaration(properties, name, value))
            return 0;
        const auto* target = properties.GetProperty(Rml::StyleSheetSpecification::GetPropertyId(name));
        if (!target)
            return 0;
        const auto direction = easing == 1 ? Rml::Tween::In : easing == 3 ? Rml::Tween::InOut : Rml::Tween::Out;
        const Rml::Tween tween{easing == 0 ? Rml::Tween::Linear : Rml::Tween::Cubic, direction};
        return element->Animate(name, *target, duration, tween, 1, false);
    }

    URHO3D_EXPORT_API int SWIGSTDCALL Urho3D_RmlCodeDocument_GetScrollMetrics(
        CodeDocument* owner, const char* id, float* top, float* width, float* height, float* contentHeight)
    {
        auto* element = owner->Find(id);
        if (!element)
            return 0;
        *top = element->GetScrollTop();
        *width = element->GetClientWidth();
        *height = element->GetClientHeight();
        *contentHeight = element->GetScrollHeight();
        return 1;
    }

    URHO3D_EXPORT_API int SWIGSTDCALL Urho3D_RmlCodeDocument_ScrollTo(
        CodeDocument* owner, const char* id, float top)
    {
        auto* element = owner->Find(id);
        if (!element)
            return 0;
        element->SetScrollTop(top);
        return 1;
    }

    URHO3D_EXPORT_API bool SWIGSTDCALL Urho3D_RmlUIComponent_BindDataModelProperty(RmlUIComponent* receiver,
        char* jarg2, GetterCallback getter, void* getterHandle, SetterCallback setter, void* setterHandle)
    {
        eastl::string* arg2 = 0;

        eastl::string name(jarg2 ? jarg2 : "");

        const auto getterHandler = WrapCSharpHandler(getter, getterHandle);
        const auto setterHandler = WrapCSharpHandler(setter, setterHandle);
        return receiver->BindDataModelProperty(name, getterHandler, setterHandler);
    }

    URHO3D_EXPORT_API bool SWIGSTDCALL Urho3D_RmlUIComponent_BindDataModelEvent(
        RmlUIComponent* receiver, char* jarg2, EventCallback callback, void* callbackHandle)
    {
        eastl::string* arg2 = 0;

        eastl::string name(jarg2 ? jarg2 : "");

        const auto callbackHandler = WrapCSharpHandler(callback, callbackHandle);
        return receiver->BindDataModelEvent(name, callbackHandler);
    }
}

} // namespace Urho3D
#endif  // URHO3D_RMLUI
