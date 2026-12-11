import { HttpErrorResponse } from '@angular/common/http';
import { Component, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, Router } from '@angular/router';
import { environment } from '../../../environments/environment';
import { AuthService } from '../../core/auth.service';
import { describeHttpError } from '../../core/http-error';
import { ErrorBannerComponent } from '../../shared/error-banner.component';
import { safeReturnUrl } from '../../shared/validators';

@Component({
  selector: 'app-login',
  standalone: true,
  imports: [FormsModule, ErrorBannerComponent],
  templateUrl: './login.component.html',
})
export class LoginComponent {
  private readonly auth = inject(AuthService);
  private readonly router = inject(Router);
  private readonly route = inject(ActivatedRoute);

  protected email = environment.devLogin?.email ?? '';
  protected password = environment.devLogin?.password ?? '';
  protected readonly loading = signal(false);
  protected readonly error = signal('');

  protected submit(): void {
    if (!this.email.trim() || !this.password) {
      this.error.set('Enter your email and password.');
      return;
    }

    this.loading.set(true);
    this.error.set('');

    this.auth.login(this.email.trim(), this.password).subscribe({
      next: () => void this.router.navigateByUrl(safeReturnUrl(this.route.snapshot.queryParamMap.get('returnUrl'))),
      error: (error: unknown) => {
        // On the sign-in call a 401 means wrong credentials, not an expired session.
        const wrongCredentials = error instanceof HttpErrorResponse && error.status === 401;
        this.error.set(wrongCredentials ? 'Incorrect email or password.' : describeHttpError(error));
        this.loading.set(false);
      },
    });
  }
}
