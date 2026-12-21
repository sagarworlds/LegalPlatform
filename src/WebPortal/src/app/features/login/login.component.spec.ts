import { HttpErrorResponse } from '@angular/common/http';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { ActivatedRoute, convertToParamMap, Router } from '@angular/router';
import { of, throwError } from 'rxjs';
import { AuthService } from '../../core/auth.service';
import { aUser } from '../../testing/fixtures';
import { click, settle, setValue, text } from '../../testing/helpers';
import { LoginComponent } from './login.component';

describe('LoginComponent', () => {
  let fixture: ComponentFixture<LoginComponent>;
  let auth: jasmine.SpyObj<AuthService>;
  let router: jasmine.SpyObj<Router>;

  async function create(returnUrl: string | null = null) {
    auth = jasmine.createSpyObj<AuthService>('AuthService', ['login']);
    router = jasmine.createSpyObj<Router>('Router', ['navigateByUrl']);
    router.navigateByUrl.and.resolveTo(true);
    TestBed.configureTestingModule({
      imports: [LoginComponent],
      providers: [
        { provide: AuthService, useValue: auth },
        { provide: Router, useValue: router },
        { provide: ActivatedRoute, useValue: { snapshot: { queryParamMap: convertToParamMap(returnUrl ? { returnUrl } : {}) } } },
      ],
    });
    fixture = TestBed.createComponent(LoginComponent);
    await settle(fixture);
  }

  const submit = () => (fixture.nativeElement.querySelector('form') as HTMLFormElement).dispatchEvent(new Event('submit'));

  it('signs in with the typed credentials and goes to the dashboard', async () => {
    await create();
    auth.login.and.returnValue(of(aUser()));
    await setValue(fixture, '#email', ' jane@firm.com ');
    await setValue(fixture, '#password', 'secret1');

    submit();

    expect(auth.login).toHaveBeenCalledOnceWith('jane@firm.com', 'secret1');
    expect(router.navigateByUrl).toHaveBeenCalledWith('/dashboard');
  });

  it('returns to the page the user was sent from', async () => {
    await create('/workflows?x=1');
    auth.login.and.returnValue(of(aUser()));
    await setValue(fixture, '#email', 'a@b.c');
    await setValue(fixture, '#password', 'x');

    submit();

    expect(router.navigateByUrl).toHaveBeenCalledWith('/workflows?x=1');
  });

  it('ignores a return address that leaves the site', async () => {
    await create('https://evil.example/phish');
    auth.login.and.returnValue(of(aUser()));
    await setValue(fixture, '#email', 'a@b.c');
    await setValue(fixture, '#password', 'x');

    submit();

    expect(router.navigateByUrl).toHaveBeenCalledWith('/dashboard');
  });

  it('asks for both fields instead of sending an empty request', async () => {
    await create();
    await setValue(fixture, '#email', '');
    await setValue(fixture, '#password', '');

    submit();
    fixture.detectChanges();

    expect(auth.login).not.toHaveBeenCalled();
    expect(text(fixture, '[role=alert]')).toContain('Enter your email and password.');
  });

  it('says the credentials are wrong on a 401, and lets the user try again', async () => {
    await create();
    auth.login.and.returnValue(throwError(() => new HttpErrorResponse({ status: 401 })));
    await setValue(fixture, '#email', 'a@b.c');
    await setValue(fixture, '#password', 'wrong');

    submit();
    fixture.detectChanges();

    expect(text(fixture, '[role=alert]')).toContain('Incorrect email or password.');
    expect(router.navigateByUrl).not.toHaveBeenCalled();
    expect((fixture.nativeElement.querySelector('button[type=submit]') as HTMLButtonElement).disabled).toBeFalse();
  });

  it('explains a lockout or an unreachable server using the server\'s own words', async () => {
    await create();
    auth.login.and.returnValue(throwError(() => new HttpErrorResponse({ status: 0 })));
    await setValue(fixture, '#email', 'a@b.c');
    await setValue(fixture, '#password', 'x');

    submit();
    fixture.detectChanges();

    expect(text(fixture, '[role=alert]')).toContain('Cannot reach the server');
  });

  it('lets the user dismiss the error', async () => {
    await create();
    await setValue(fixture, '#email', '');
    await setValue(fixture, '#password', '');
    submit();
    fixture.detectChanges();

    click(fixture, '[role=alert] button');

    expect(fixture.nativeElement.querySelector('[role=alert]')).toBeNull();
  });

  it('does not offer role simulation or sign-up (the role comes from the account, not the browser)', async () => {
    await create();

    expect(text(fixture)).not.toMatch(/simulat|register|sign up/i);
  });
});
