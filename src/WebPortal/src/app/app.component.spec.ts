import { signal } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter, Router } from '@angular/router';
import { AuthService } from './core/auth.service';
import { CurrentUser } from './core/models';
import { AppComponent } from './app.component';
import { aUser, GUID_B } from './testing/fixtures';
import { all, click, settle, text } from './testing/helpers';

describe('AppComponent (shell)', () => {
  let fixture: ComponentFixture<AppComponent>;
  let auth: { user: ReturnType<typeof signal<CurrentUser | null>>; isAuthenticated: ReturnType<typeof signal<boolean>>; hasAnyRole: (roles: readonly string[]) => boolean; logout: jasmine.Spy };

  async function create(user: CurrentUser | null) {
    const current = signal<CurrentUser | null>(user);
    auth = {
      user: current,
      isAuthenticated: signal(user !== null),
      hasAnyRole: (roles) => !!current() && roles.some((r) => current()!.roles.includes(r)),
      logout: jasmine.createSpy('logout'),
    };
    TestBed.configureTestingModule({ imports: [AppComponent], providers: [provideRouter([]), { provide: AuthService, useValue: auth }] });
    fixture = TestBed.createComponent(AppComponent);
    await settle(fixture);
  }

  const navLabels = () => all(fixture, 'nav a').map((a) => a.textContent?.trim());

  it('shows who is signed in, with their roles and organization', async () => {
    await create(aUser({ roles: ['Attorney', 'Paralegal'] }));

    expect(text(fixture, 'header')).toContain('Jane Doe');
    expect(text(fixture, '[data-testid=user-roles]')).toBe('Attorney, Paralegal');
    expect(text(fixture, 'header')).toContain(`org ${GUID_B.substring(0, 8)}`);
  });

  it('warns when the account is not in an organization yet', async () => {
    await create(aUser({ tenantId: null }));

    expect(text(fixture, 'header')).toContain('no organization');
  });

  const pages: Record<string, string[]> = {
    Attorney: ['Dashboard', 'Cases', 'Documents', 'Workflows', 'Search', 'Notifications'],
    ComplianceOfficer: ['Dashboard', 'Cases', 'Documents', 'Workflows', 'Search', 'Notifications', 'Audit Logs'],
    Client: ['Cases', 'Documents', 'Search', 'Notifications'],
    SecurityAuditor: ['Notifications', 'Audit Logs'],
    User: ['Notifications'],
  };

  for (const [role, labels] of Object.entries(pages)) {
    it(`offers ${role} only the pages the role can open`, async () => {
      await create(aUser({ roles: [role] }));

      expect(navLabels()).toEqual(labels);
    });
  }

  it('shows no navigation and no user when nobody is signed in', async () => {
    await create(null);

    expect(fixture.nativeElement.querySelector('nav')).toBeNull();
    expect(text(fixture, 'header')).not.toContain('Sign out');
  });

  it('signs out and goes to the sign-in page', async () => {
    await create(aUser());
    const navigate = spyOn(TestBed.inject(Router), 'navigate').and.resolveTo(true);

    click(fixture, 'header button');

    expect(auth.logout).toHaveBeenCalled();
    expect(navigate).toHaveBeenCalledWith(['/login']);
  });
});
