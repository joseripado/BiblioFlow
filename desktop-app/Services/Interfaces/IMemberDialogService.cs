using BiblioFlow.Desktop.Models;

namespace BiblioFlow.Desktop.Services.Interfaces;

public interface IMemberDialogService
{
    Task<bool> ShowMemberDetailsAsync(MemberProfile member);
    Task<MemberProfile?> ShowNewMemberAsync(IMemberService memberService);
}
